using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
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
    }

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
                .Returns((Guid itemId, Guid _) => itemId == AllowedItem ? Mock.Of<BaseItem>() : null);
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
