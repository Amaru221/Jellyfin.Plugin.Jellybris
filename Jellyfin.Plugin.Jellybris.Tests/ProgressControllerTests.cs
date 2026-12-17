using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Jellyfin.Plugin.Jellybris.Validation;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ProgressControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AllowedItem = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid AllowedItem2 = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ForbiddenItem = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void Controller_HasApiControllerAuthorizeAndExpectedRoutes()
    {
        var type = typeof(ProgressController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>(false));
        var route = type.GetCustomAttribute<RouteAttribute>(false)!;
        Assert.Equal("Jellybris/Progress", route.Template);

        var get = GetMethod(nameof(ProgressController.Get)).GetCustomAttribute<HttpGetAttribute>(false)!;
        Assert.Equal("{itemId}", get.Template);
        var put = GetMethod(nameof(ProgressController.Put)).GetCustomAttribute<HttpPutAttribute>(false)!;
        Assert.Equal("{itemId}", put.Template);
        var putBatch = GetMethod(nameof(ProgressController.PutBatch)).GetCustomAttribute<HttpPutAttribute>(false)!;
        Assert.Equal("batch", putBatch.Template);
    }

    [Fact]
    public async Task List_ReturnsOnlyAuthenticatedUsersProgressNewestFirst()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var firstTime = fixture.Clock.UtcNow;
        AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            NewRequest() with { Percentage = 20, LastReadAt = firstTime }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        var secondTime = fixture.Clock.UtcNow;
        AssertOk(await controller.Put(
            AllowedItem2.ToString("D"),
            NewRequest() with { Percentage = 60, LastReadAt = secondTime }));

        var list = AssertOk(await controller.List());
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(AllowedItem2.ToString("D"), list.Items[0].ItemId);
        Assert.Equal(AllowedItem.ToString("D"), list.Items[1].ItemId);

        var emptyOtherUser = AssertOk(await fixture.CreateController(UserB).List());
        Assert.Empty(emptyOtherUser.Items);

        var anonymous = await fixture.CreateController(null).List();
        Assert.IsType<UnauthorizedResult>(anonymous.Result);
    }

    [Fact]
    public async Task Get_ReturnsStoredProgressOrNotFound()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var missing = await controller.Get(AllowedItem.ToString("D"));
        var notFound = Assert.IsType<NotFoundObjectResult>(missing.Result);
        var error = Assert.IsType<ApiErrorResponse>(notFound.Value);
        Assert.Equal("not_found", error.Code);

        var saved = AssertOk(await controller.Put(AllowedItem.ToString("D"), NewRequest()));
        var loaded = AssertOk(await controller.Get(AllowedItem.ToString("D")));
        Assert.Equal(saved, loaded);
    }

    [Fact]
    public async Task GetAndPut_RejectMissingAuthenticationInvalidRouteAndForbiddenItem()
    {
        using var fixture = new ControllerFixture();

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, ReadingProgressDto>(
            anonymous.Get(AllowedItem.ToString("D")));
        await AssertFailure<UnauthorizedResult, ReadingProgressDto>(
            anonymous.Put(AllowedItem.ToString("D"), NewRequest()));

        var controller = fixture.CreateController(UserA);
        await AssertFailure<BadRequestObjectResult, ReadingProgressDto>(controller.Get("not-a-guid"));
        await AssertFailure<BadRequestObjectResult, ReadingProgressDto>(
            controller.Get(Guid.Empty.ToString("D")));
        await AssertFailure<BadRequestObjectResult, ReadingProgressDto>(
            controller.Put("not-a-guid", NewRequest()));
        await AssertFailure<ForbidResult, ReadingProgressDto>(
            controller.Get(ForbiddenItem.ToString("D")));
        await AssertFailure<ForbidResult, ReadingProgressDto>(
            controller.Put(ForbiddenItem.ToString("D"), NewRequest()));

        Assert.Null(await fixture.Store.GetProgressAsync(UserA, AllowedItem.ToString("D")));
    }

    [Fact]
    public async Task Put_ValidatesBodyAndReturnsStructuredErrors()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var nullBody = await AssertFailure<BadRequestObjectResult, ReadingProgressDto>(
            controller.Put(AllowedItem.ToString("D"), null));
        var nullError = Assert.IsType<ApiErrorResponse>(nullBody.Value);
        Assert.Equal("validation_error", nullError.Code);

        await AssertFailure<BadRequestObjectResult, ReadingProgressDto>(
            controller.Put(AllowedItem.ToString("D"), new ReadingProgressUpdateRequest { Percentage = 101 }));
        await AssertFailure<BadRequestObjectResult, ReadingProgressDto>(
            controller.Put(AllowedItem.ToString("D"), new ReadingProgressUpdateRequest
            {
                CurrentPage = 5,
                TotalPages = 4
            }));
        Assert.Null(await fixture.Store.GetProgressAsync(UserA, AllowedItem.ToString("D")));
    }

    [Fact]
    public async Task Put_DerivesUserIdFromClaimsAndIncrementsRevision()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var clientLastReadAt = fixture.Clock.UtcNow.AddSeconds(-5);
        var request = NewRequest() with { LastReadAt = clientLastReadAt };

        var created = AssertOk(await controller.Put(AllowedItem.ToString("D"), request));
        Assert.Equal(UserA, created.UserId);
        Assert.Equal(AllowedItem.ToString("D"), created.ItemId);
        Assert.Equal(42.5, created.Percentage);
        Assert.Equal("epubcfi(/6/4!/4/2/1:5)", created.Position);
        Assert.Equal(3, created.ChapterIndex);
        Assert.Equal("Chapter Three", created.ChapterTitle);
        Assert.Equal("device-1", created.DeviceId);
        Assert.Equal(clientLastReadAt, created.LastReadAt);
        Assert.Equal(fixture.Clock.UtcNow, created.UpdatedAt);
        Assert.Equal(1, created.Revision);

        Assert.NotNull(await fixture.Store.GetProgressAsync(UserA, AllowedItem.ToString("D")));
        Assert.Null(await fixture.Store.GetProgressAsync(UserB, AllowedItem.ToString("D")));

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var updated = AssertOk(await fixture.CreateController(UserA).Put(
            AllowedItem.ToString("D"),
            request with
            {
                Percentage = 80,
                IsFinished = true,
                LastReadAt = fixture.Clock.UtcNow
            }));

        Assert.Equal(2, updated.Revision);
        Assert.Equal(80, updated.Percentage);
        Assert.True(updated.IsFinished);
        Assert.Equal(fixture.Clock.UtcNow, updated.UpdatedAt);
    }

    [Fact]
    public async Task Put_Returns409WithCurrentServerProgressWhenLastReadAtIsStale()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var serverLastReadAt = fixture.Clock.UtcNow;
        var current = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            NewRequest() with { LastReadAt = serverLastReadAt }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        var staleRequest = NewRequest() with
        {
            Percentage = 10,
            Position = "stale-cfi",
            ChapterIndex = 0,
            ChapterTitle = "Stale",
            DeviceId = "stale-device",
            LastReadAt = serverLastReadAt.AddMinutes(-30)
        };
        var result = await controller.Put(AllowedItem.ToString("D"), staleRequest);
        var conflict = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var dto = Assert.IsType<ReadingProgressDto>(conflict.Value);
        Assert.Equal(current, dto);
        Assert.Equal("epubcfi(/6/4!/4/2/1:5)", dto.Position);
        Assert.Equal(1, dto.Revision);

        var stored = await fixture.Store.GetProgressAsync(UserA, AllowedItem.ToString("D"));
        Assert.Equal(current, ReadingProgressDto.FromRecord(stored!));

        var equalResult = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            NewRequest() with { Percentage = 55, LastReadAt = serverLastReadAt }));
        Assert.Equal(2, equalResult.Revision);
        Assert.Equal(55, equalResult.Percentage);

        fixture.Clock.Advance(TimeSpan.FromSeconds(10));
        var newerResult = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            NewRequest() with { Percentage = 60, LastReadAt = fixture.Clock.UtcNow }));
        Assert.Equal(3, newerResult.Revision);
    }

    [Fact]
    public async Task PutBatch_AppliesValidItemsAndReportsConflictsPerItem()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var serverLastReadAt = fixture.Clock.UtcNow;

        var existing = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            NewRequest() with
            {
                Percentage = 60,
                Position = "server-cfi",
                LastReadAt = serverLastReadAt
            }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var batchTime = fixture.Clock.UtcNow;

        var response = AssertOk(await controller.PutBatch(new ReadingProgressBatchRequest
        {
            Changes = new[]
            {
                NewEntry(
                    AllowedItem,
                    10,
                    "stale-cfi",
                    serverLastReadAt.AddMinutes(-30)),
                NewEntry(
                    AllowedItem2,
                    30,
                    "fresh-cfi",
                    batchTime)
            }
        }));

        Assert.Equal(1, response.Applied);
        Assert.Equal(1, response.Conflicts);
        Assert.Equal(2, response.Results.Count);

        var conflict = response.Results[0];
        Assert.Equal(AllowedItem.ToString("D"), conflict.ItemId);
        Assert.True(conflict.Conflict);
        Assert.Equal(existing, conflict.Progress);
        Assert.Equal("server-cfi", conflict.Progress.Position);

        var applied = response.Results[1];
        Assert.Equal(AllowedItem2.ToString("D"), applied.ItemId);
        Assert.False(applied.Conflict);
        Assert.Equal(30, applied.Progress.Percentage);
        Assert.Equal("fresh-cfi", applied.Progress.Position);
        Assert.Equal(UserA, applied.Progress.UserId);
        Assert.Equal(batchTime, applied.Progress.LastReadAt);
        Assert.Equal(batchTime, applied.Progress.UpdatedAt);
        Assert.Equal(1, applied.Progress.Revision);

        Assert.Equal(existing, ReadingProgressDto.FromRecord(
            (await fixture.Store.GetProgressAsync(UserA, AllowedItem.ToString("D")))!));
        Assert.Equal(applied.Progress, ReadingProgressDto.FromRecord(
            (await fixture.Store.GetProgressAsync(UserA, AllowedItem2.ToString("D")))!));
        Assert.Null(await fixture.Store.GetProgressAsync(UserB, AllowedItem.ToString("D")));
        Assert.Null(await fixture.Store.GetProgressAsync(UserB, AllowedItem2.ToString("D")));
        Assert.Null(await fixture.Store.GetProgressAsync(UserA, ForbiddenItem.ToString("D")));
    }

    [Fact]
    public async Task PutBatch_RejectsMissingAuthenticationAndInvalidPayloads()
    {
        using var fixture = new ControllerFixture();

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, ReadingProgressBatchResponse>(
            anonymous.PutBatch(new ReadingProgressBatchRequest()));

        var controller = fixture.CreateController(UserA);
        var nullBody = await AssertFailure<BadRequestObjectResult, ReadingProgressBatchResponse>(
            controller.PutBatch(null));
        var error = Assert.IsType<ApiErrorResponse>(nullBody.Value);
        Assert.Equal("validation_error", error.Code);

        await AssertFailure<BadRequestObjectResult, ReadingProgressBatchResponse>(
            controller.PutBatch(new ReadingProgressBatchRequest { Changes = null! }));
        await AssertFailure<BadRequestObjectResult, ReadingProgressBatchResponse>(
            controller.PutBatch(new ReadingProgressBatchRequest
            {
                Changes = new[] { new ReadingProgressBatchEntry { ItemId = "not-a-guid", Percentage = 10 } }
            }));
        await AssertFailure<BadRequestObjectResult, ReadingProgressBatchResponse>(
            controller.PutBatch(new ReadingProgressBatchRequest
            {
                Changes = new[]
                {
                    NewEntry(AllowedItem, 10, "a", null),
                    NewEntry(AllowedItem, 20, "b", null)
                }
            }));
        await AssertFailure<BadRequestObjectResult, ReadingProgressBatchResponse>(
            controller.PutBatch(new ReadingProgressBatchRequest
            {
                Changes = new[] { NewEntry(AllowedItem, 101, "bad", null) }
            }));

        var tooMany = Enumerable.Range(0, ReadingProgressValidator.MaxBatchSize + 1)
            .Select(_ => new ReadingProgressBatchEntry { ItemId = Guid.NewGuid().ToString("D"), Percentage = 1 })
            .ToArray();
        await AssertFailure<BadRequestObjectResult, ReadingProgressBatchResponse>(
            controller.PutBatch(new ReadingProgressBatchRequest { Changes = tooMany }));

        Assert.Null(await fixture.Store.GetProgressAsync(UserA, AllowedItem.ToString("D")));
    }

    [Fact]
    public async Task PutBatch_RejectsForbiddenItemWithoutPartialWrites()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        await AssertFailure<ForbidResult, ReadingProgressBatchResponse>(
            controller.PutBatch(new ReadingProgressBatchRequest
            {
                Changes = new[]
                {
                    NewEntry(AllowedItem, 15, "allowed", null),
                    NewEntry(ForbiddenItem, 25, "denied", null)
                }
            }));

        Assert.Null(await fixture.Store.GetProgressAsync(UserA, AllowedItem.ToString("D")));
        Assert.Null(await fixture.Store.GetProgressAsync(UserA, ForbiddenItem.ToString("D")));
    }

    [Fact]
    public async Task PutBatch_EmptyBatchReturnsZeroCounts()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var response = AssertOk(await controller.PutBatch(new ReadingProgressBatchRequest()));

        Assert.Equal(0, response.Applied);
        Assert.Equal(0, response.Conflicts);
        Assert.Empty(response.Results);
    }

    [Fact]
    public async Task Put_WithoutLastReadAtUsesServerClock()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var saved = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            NewRequest() with { LastReadAt = null }));

        Assert.Equal(fixture.Clock.UtcNow, saved.LastReadAt);
        Assert.Equal(fixture.Clock.UtcNow, saved.UpdatedAt);
    }

    [Fact]
    public void ProgressDtos_SerializeWithCamelCaseContract()
    {
        var dto = new ReadingProgressDto
        {
            UserId = UserA,
            ItemId = AllowedItem.ToString("D"),
            Percentage = 50,
            Position = "cfi",
            CurrentPage = 1,
            TotalPages = 2,
            ChapterIndex = 3,
            ChapterTitle = "Title",
            PageInChapter = 4,
            TotalPagesInChapter = 5,
            DeviceId = "device",
            LastReadAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Revision = 7
        };
        var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        foreach (var property in new[]
        {
            "userId", "itemId", "percentage", "position", "isFinished", "currentPage",
            "totalPages", "chapterIndex", "chapterTitle", "pageInChapter",
            "totalPagesInChapter", "deviceId", "lastReadAt", "updatedAt", "revision"
        })
        {
            Assert.True(document.RootElement.TryGetProperty(property, out _), property);
        }

        var request = JsonSerializer.Deserialize<ReadingProgressUpdateRequest>(
            """
            {
              "percentage": 25.5,
              "position": "cfi",
              "isFinished": false,
              "currentPage": 2,
              "totalPages": 8,
              "chapterIndex": 1,
              "chapterTitle": "Ch",
              "pageInChapter": 1,
              "totalPagesInChapter": 4,
              "deviceId": "dev",
              "lastReadAt": "2026-12-16T10:00:00Z"
            }
            """,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(request);
        Assert.Equal(25.5, request.Percentage);
        Assert.Equal(8, request.TotalPages);
        Assert.Equal("Ch", request.ChapterTitle);
        Assert.Equal(DateTimeKind.Utc, request.LastReadAt!.Value.Kind);

        var batchResponse = new ReadingProgressBatchResponse
        {
            Applied = 1,
            Conflicts = 1,
            Results = new[]
            {
                new ReadingProgressBatchResult
                {
                    ItemId = AllowedItem.ToString("D"),
                    Conflict = false,
                    Progress = dto
                }
            }
        };
        var batchJson = JsonSerializer.Serialize(
            batchResponse,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var batchDocument = JsonDocument.Parse(batchJson);
        Assert.Equal(1, batchDocument.RootElement.GetProperty("applied").GetInt32());
        Assert.Equal(1, batchDocument.RootElement.GetProperty("conflicts").GetInt32());
        var resultElement = batchDocument.RootElement.GetProperty("results")[0];
        Assert.Equal(AllowedItem.ToString("D"), resultElement.GetProperty("itemId").GetString());
        Assert.False(resultElement.GetProperty("conflict").GetBoolean());
        Assert.Equal(50, resultElement.GetProperty("progress").GetProperty("percentage").GetDouble());

        var batchRequest = JsonSerializer.Deserialize<ReadingProgressBatchRequest>(
            """
            {
              "changes": [
                {
                  "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
                  "percentage": 12.5,
                  "position": "cfi",
                  "isFinished": true,
                  "lastReadAt": "2026-12-16T10:00:00Z"
                }
              ]
            }
            """,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(batchRequest);
        var entry = Assert.Single(batchRequest.Changes);
        Assert.Equal(AllowedItem.ToString("D"), entry.ItemId);
        Assert.Equal(12.5, entry.Percentage);
        Assert.Equal("cfi", entry.Position);
        Assert.True(entry.IsFinished);
        Assert.Equal(DateTimeKind.Utc, entry.LastReadAt!.Value.Kind);
    }

    private static ReadingProgressBatchEntry NewEntry(
        Guid itemId,
        double percentage,
        string position,
        DateTime? lastReadAt) => new()
    {
        ItemId = itemId.ToString("D"),
        Percentage = percentage,
        Position = position,
        CurrentPage = 2,
        TotalPages = 10,
        ChapterIndex = 1,
        ChapterTitle = "Chapter",
        PageInChapter = 1,
        TotalPagesInChapter = 3,
        DeviceId = "batch-device",
        LastReadAt = lastReadAt
    };

    private static MethodInfo GetMethod(string name) =>
        typeof(ProgressController)
            .GetMethods()
            .Single(m => m.Name == name && m.IsPublic);

    private static ReadingProgressUpdateRequest NewRequest() => new()
    {
        Percentage = 42.5,
        Position = "epubcfi(/6/4!/4/2/1:5)",
        IsFinished = false,
        CurrentPage = 12,
        TotalPages = 40,
        ChapterIndex = 3,
        ChapterTitle = "Chapter Three",
        PageInChapter = 2,
        TotalPagesInChapter = 9,
        DeviceId = "device-1"
    };

    private static async Task<TExpected> AssertFailure<TExpected, TValue>(Task<ActionResult<TValue>> action)
    {
        var result = await action;
        return Assert.IsType<TExpected>(result.Result);
    }

    private static T AssertOk<T>(ActionResult<T> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsType<T>(ok.Value);
    }

    private sealed class ControllerFixture : IDisposable
    {
        private readonly SqliteTestDatabase _database = new();
        private readonly Mock<ILibraryManager> _libraryManager = new();

        public ControllerFixture()
        {
            Clock = new TestClock();
            Store = new SqliteAnnotationStore(_database.DatabasePath, Clock.Now);
            _libraryManager
                .Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>()))
                .Returns((Guid itemId, Guid _) => itemId == AllowedItem || itemId == AllowedItem2
                    ? Mock.Of<BaseItem>()
                    : null);
        }

        public TestClock Clock { get; }

        public SqliteAnnotationStore Store { get; }

        public ProgressController CreateController(Guid? userId)
        {
            var controller = new ProgressController(Store, _libraryManager.Object);
            var claims = userId is null
                ? Array.Empty<Claim>()
                : new[] { new Claim("Jellyfin-UserId", userId.Value.ToString("D")) };
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"))
                }
            };
            return controller;
        }

        public void Dispose()
        {
            _database.Dispose();
        }
    }
}
