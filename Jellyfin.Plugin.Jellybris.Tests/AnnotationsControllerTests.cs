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
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class AnnotationsControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AllowedItem1 = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid AllowedItem2 = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ForbiddenItem = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private const string IdA1 = "00000000-0000-0000-0000-000000000001";
    private const string IdA2 = "00000000-0000-0000-0000-000000000002";
    private const string IdB1 = "00000000-0000-0000-0000-000000000003";
    private const string IdValid = "00000000-0000-0000-0000-000000000004";
    private const string IdForbidden = "00000000-0000-0000-0000-000000000005";
    private const string IdUnknown = "00000000-0000-0000-0000-000000000006";
    private const string IdMissing = "00000000-0000-0000-0000-000000000007";
    private const string IdDifferent = "00000000-0000-0000-0000-000000000008";
    private const string IdSync1 = "00000000-0000-0000-0000-000000000009";

    [Fact]
    public void Controller_HasApiControllerAuthorizeAndExpectedRoutes()
    {
        var type = typeof(AnnotationsController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>(false));
        var route = type.GetCustomAttribute<RouteAttribute>(false)!;
        Assert.Equal("Jellybris/Annotations", route.Template);

        Assert.NotNull(GetMethod(nameof(AnnotationsController.List)).GetCustomAttribute<HttpGetAttribute>(false));
        Assert.NotNull(GetMethod(nameof(AnnotationsController.Upsert)).GetCustomAttribute<HttpPostAttribute>(false));
        var put = GetMethod(nameof(AnnotationsController.Update)).GetCustomAttribute<HttpPutAttribute>(false)!;
        Assert.Equal("{id}", put.Template);
        var delete = GetMethod(nameof(AnnotationsController.Delete)).GetCustomAttribute<HttpDeleteAttribute>(false)!;
        Assert.Equal("{id}", delete.Template);
        var sync = GetMethod(nameof(AnnotationsController.Sync)).GetCustomAttribute<HttpPostAttribute>(false)!;
        Assert.Equal("Sync", sync.Template);
    }

    [Fact]
    public async Task List_ReturnsOnlyCurrentUsersNonDeletedAnnotations()
    {
        using var fixture = new ControllerFixture();
        await fixture.Store.UpsertAsync(NewRecord(IdA1, UserA, AllowedItem1, "mine"));
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        await fixture.Store.UpsertAsync(NewRecord(IdA2, UserA, AllowedItem1, "deleted"));
        await fixture.Store.SoftDeleteAsync(UserA, IdA2);
        await fixture.Store.UpsertAsync(NewRecord(IdB1, UserB, AllowedItem1, "theirs"));

        var controller = fixture.CreateController(UserA);
        var result = await controller.List(AllowedItem1.ToString("D"));

        var list = AssertOkList(result);
        var annotation = Assert.Single(list);
        Assert.Equal(IdA1, annotation.Id);
        Assert.Equal(UserA, annotation.UserId);

        var withDeleted = AssertOkList(await controller.List(AllowedItem1.ToString("D"), includeDeleted: true));
        Assert.Equal(2, withDeleted.Count);
        Assert.Contains(withDeleted, a => a.Id == IdA2 && a.DeletedAt is not null);
    }

    [Fact]
    public async Task List_RejectsMissingAuthenticationInvalidItemAndForbiddenItem()
    {
        using var fixture = new ControllerFixture();

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, IReadOnlyList<AnnotationDto>>(
            anonymous.List(AllowedItem1.ToString("D")));

        var controller = fixture.CreateController(UserA);
        await AssertFailure<BadRequestObjectResult, IReadOnlyList<AnnotationDto>>(controller.List(null));
        await AssertFailure<BadRequestObjectResult, IReadOnlyList<AnnotationDto>>(controller.List("not-a-guid"));
        await AssertFailure<ForbidResult, IReadOnlyList<AnnotationDto>>(controller.List(ForbiddenItem.ToString("D")));
    }

    [Fact]
    public async Task Upsert_DerivesUserIdFromClaimsAndUpsertsWithServerRevision()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var request = NewRequest(IdA1, AllowedItem1, "first note");

        var created = AssertOk(await controller.Upsert(request));
        Assert.Equal(UserA, created.UserId);
        Assert.Equal(1, created.Revision);
        Assert.Equal("first note", created.Note);
        Assert.NotNull(await fixture.Store.GetByIdAsync(UserA, IdA1));
        Assert.Null(await fixture.Store.GetByIdAsync(UserB, IdA1));
        Assert.Equal(created.CreatedAt, created.UpdatedAt);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var secondController = fixture.CreateController(UserA);
        var updated = AssertOk(await secondController.Upsert(request with { Note = "updated note" }));

        Assert.Equal(2, updated.Revision);
        Assert.Equal(created.CreatedAt, updated.CreatedAt);
        Assert.True(updated.UpdatedAt > created.UpdatedAt);
        Assert.Equal("updated note", updated.Note);
    }

    [Fact]
    public async Task Upsert_ValidatesPayloadAndItemAccess()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        await AssertFailure<BadRequestObjectResult, AnnotationDto>(controller.Upsert(null));
        await AssertFailure<BadRequestObjectResult, AnnotationDto>(
            controller.Upsert(NewRequest("", AllowedItem1, "no id")));
        await AssertFailure<BadRequestObjectResult, AnnotationDto>(
            controller.Upsert(NewRequest(IdA1, AllowedItem1, "bad item") with { ItemId = "invalid" }));
        await AssertFailure<BadRequestObjectResult, AnnotationDto>(
            controller.Upsert(NewRequest(IdA1, AllowedItem1, "bad format") with { Format = "" }));
        await AssertFailure<BadRequestObjectResult, AnnotationDto>(
            controller.Upsert(NewRequest(IdA1, AllowedItem1, "bad page") with { Page = -1 }));
        await AssertFailure<ForbidResult, AnnotationDto>(
            controller.Upsert(NewRequest(IdA1, ForbiddenItem, "denied")));
        Assert.Null(await fixture.Store.GetByIdAsync(UserA, IdA1));
    }

    [Fact]
    public async Task Update_EditsExistingOnlyForOwnerAndPreservesItemAndCreatedAt()
    {
        using var fixture = new ControllerFixture();
        var owner = fixture.CreateController(UserA);
        var created = AssertOk(await owner.Upsert(NewRequest(IdA1, AllowedItem1, "original")));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        var otherUser = fixture.CreateController(UserB);
        await AssertFailure<NotFoundObjectResult, AnnotationDto>(
            otherUser.Update(IdA1, NewRequest(IdA1, AllowedItem1, "hijack")));

        await AssertFailure<BadRequestObjectResult, AnnotationDto>(
            owner.Update(IdA1, NewRequest(IdDifferent, AllowedItem1, "mismatch")));
        await AssertFailure<BadRequestObjectResult, AnnotationDto>(
            owner.Update(IdA1, NewRequest(IdA1, AllowedItem2, "move item")));
        await AssertFailure<NotFoundObjectResult, AnnotationDto>(
            owner.Update(IdMissing, NewRequest(IdMissing, AllowedItem1, IdMissing)));

        var updated = AssertOk(await owner.Update(IdA1, NewRequest(IdA1, AllowedItem1, "edited")));
        Assert.Equal(2, updated.Revision);
        Assert.Equal("edited", updated.Note);
        Assert.Equal(AllowedItem1.ToString("D"), updated.ItemId);
        Assert.Equal(created.CreatedAt, updated.CreatedAt);
        Assert.True(updated.UpdatedAt > created.UpdatedAt);
    }

    [Fact]
    public async Task Delete_SoftDeletesOnlyOwnersAnnotation()
    {
        using var fixture = new ControllerFixture();
        var owner = fixture.CreateController(UserA);
        await owner.Upsert(NewRequest(IdA1, AllowedItem1, "to delete"));

        var otherUser = fixture.CreateController(UserB);
        await AssertFailure<NotFoundObjectResult, AnnotationDto>(otherUser.Delete(IdA1));

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var deleted = AssertOk(await owner.Delete(IdA1));
        Assert.Equal(2, deleted.Revision);
        Assert.NotNull(deleted.DeletedAt);
        Assert.Equal(fixture.Clock.UtcNow, deleted.DeletedAt);
        Assert.Empty(AssertOkList(await owner.List(AllowedItem1.ToString("D"))));

        await AssertFailure<NotFoundObjectResult, AnnotationDto>(owner.Delete(IdUnknown));
    }

    [Fact]
    public async Task Sync_AppliesBatchAndReturnsChangesIncludingTombstones()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var existing = AssertOk(await controller.Upsert(NewRequest(IdA1, AllowedItem1, "original")));
        var since = existing.UpdatedAt;
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        var response = AssertOk(await controller.Sync(new SyncRequest
        {
            Since = since,
            Changes = new[]
            {
                NewRequest(IdA2, AllowedItem2, "new"),
                NewRequest(IdA1, AllowedItem1, "deleted") with { DeletedAt = fixture.Clock.UtcNow }
            }
        }));

        Assert.Equal(2, response.Applied);
        Assert.Equal(2, response.Annotations.Count);
        Assert.Contains(response.Annotations, a => a.Id == IdA2 && a.Note == "new" && a.Revision == 1);
        var tombstone = response.Annotations.Single(a => a.Id == IdA1);
        Assert.Equal(2, tombstone.Revision);
        Assert.NotNull(tombstone.DeletedAt);

        var filtered = AssertOk(await controller.Sync(new SyncRequest
        {
            Since = since,
            ItemId = AllowedItem2.ToString("D")
        }));
        Assert.Equal(0, filtered.Applied);
        Assert.Equal(IdA2, Assert.Single(filtered.Annotations).Id);
    }

    [Fact]
    public async Task Sync_RejectsForbiddenOrInvalidChangesWithoutPartialWrites()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        await AssertFailure<ForbidResult, SyncResponse>(controller.Sync(new SyncRequest
        {
            Changes = new[]
            {
                NewRequest(IdValid, AllowedItem1, "would be saved"),
                NewRequest(IdForbidden, ForbiddenItem, "denied")
            }
        }));
        Assert.Null(await fixture.Store.GetByIdAsync(UserA, IdValid));

        await AssertFailure<BadRequestObjectResult, SyncResponse>(controller.Sync(new SyncRequest
        {
            Changes = new[] { NewRequest("", AllowedItem1, "invalid") }
        }));
        await AssertFailure<ForbidResult, SyncResponse>(controller.Sync(new SyncRequest
        {
            ItemId = ForbiddenItem.ToString("D")
        }));
    }

    [Fact]
    public void Dtos_SerializeWithLowercaseKindAndCamelCaseProperties()
    {
        var dto = new AnnotationDto
        {
            Id = IdA1,
            UserId = UserA,
            ItemId = AllowedItem1.ToString("D"),
            Kind = AnnotationKind.Bookmark,
            Format = "pdf",
            Rects = new[] { 0.1, 0.2, 0.3, 0.4 },
            Color = 0xFFFFEB3BL,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Revision = 1
        };
        var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        Assert.Equal("bookmark", document.RootElement.GetProperty("kind").GetString());
        Assert.Equal(UserA, document.RootElement.GetProperty("userId").GetGuid());
        Assert.True(document.RootElement.TryGetProperty("selectedText", out _));

        var request = JsonSerializer.Deserialize<AnnotationUpsertRequest>(
            """
            {
              "id": "00000000-0000-0000-0000-000000000099",
              "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
              "kind": "note",
              "format": "epub",
              "note": "hello",
              "rects": [0.1, 0.2]
            }
            """,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(request);
        Assert.Equal(AnnotationKind.Note, request.Kind);
        Assert.Equal(new[] { 0.1, 0.2 }, request.Rects);
    }

    private static MethodInfo GetMethod(string name) =>
        typeof(AnnotationsController)
            .GetMethods()
            .Single(m => m.Name == name && m.IsPublic);

    private static AnnotationUpsertRequest NewRequest(string id, Guid itemId, string note) => new()
    {
        Id = id,
        ItemId = itemId.ToString("D"),
        Kind = AnnotationKind.Highlight,
        Format = "epub",
        CfiStart = "epubcfi(/6/4!/4/2/1:0)",
        CfiEnd = "epubcfi(/6/4!/4/2/1:10)",
        Page = 1,
        Rects = new[] { 0.1, 0.2, 0.8, 0.3 },
        SelectedText = "selected",
        Note = note,
        Color = 0xFFFFEB3BL
    };

    private static AnnotationRecord NewRecord(string id, Guid userId, Guid itemId, string note) => new()
    {
        Id = id,
        UserId = userId,
        ItemId = itemId.ToString("D"),
        Kind = AnnotationKind.Highlight,
        Format = "pdf",
        Page = 1,
        Rects = new[] { 0.1, 0.2, 0.8, 0.3 },
        SelectedText = "selected",
        Note = note,
        Color = 0xFFFFEB3BL,
        CreatedAt = DateTime.UtcNow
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

    private static IReadOnlyList<AnnotationDto> AssertOkList(ActionResult<IReadOnlyList<AnnotationDto>> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsAssignableFrom<IReadOnlyList<AnnotationDto>>(ok.Value);
    }

    private sealed class ControllerFixture : IDisposable
    {
        private readonly SqliteTestDatabase _database = new();
        private readonly Mock<ILibraryManager> _libraryManager = new();

        public ControllerFixture()
        {
            Clock = new TestClock();
            Store = new SqliteAnnotationStore(_database.DatabasePath, Clock.Now);

            var allowed = new[] { AllowedItem1, AllowedItem2 };
            _libraryManager
                .Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>()))
                .Returns((Guid itemId, Guid _) => allowed.Contains(itemId) ? Mock.Of<BaseItem>() : null);
        }

        public TestClock Clock { get; }

        public SqliteAnnotationStore Store { get; }

        public AnnotationsController CreateController(Guid? userId)
        {
            var controller = new AnnotationsController(
                Store,
                _libraryManager.Object,
                NullLogger<AnnotationsController>.Instance);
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
