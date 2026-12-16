using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Jellyfin.Plugin.Jellybris.Validation;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class AnnotationsIntegrationTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid SharedItem = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid PrivateItemA = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private const string IdA1 = "00000000-0000-0000-0000-000000000001";
    private const string IdB1 = "00000000-0000-0000-0000-000000000002";

    [Fact]
    public async Task TwoUsers_FullLifecycleIsIsolatedAndPersistsAcrossStoreInstances()
    {
        using var database = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(database.DatabasePath, clock.Now);
        var library = CreateLibrary((UserA, SharedItem), (UserB, SharedItem));

        var controllerA = CreateController(store, library, UserA);
        var controllerB = CreateController(store, library, UserB);

        var createdA = AssertOk(await controllerA.Upsert(ValidRequest(SharedItem, "from A")));
        clock.Advance(TimeSpan.FromSeconds(1));
        var createdB = AssertOk(await controllerB.Upsert(ValidRequest(SharedItem, "from B") with { Id = IdB1 }));

        Assert.Equal(UserA, createdA.UserId);
        Assert.Equal(UserB, createdB.UserId);
        Assert.Equal("from A", createdA.Note);
        Assert.Equal("from B", createdB.Note);

        Assert.Equal("from A", Assert.Single(AssertOkList(await controllerA.List(SharedItem.ToString("D")))).Note);
        Assert.Equal("from B", Assert.Single(AssertOkList(await controllerB.List(SharedItem.ToString("D")))).Note);

        await AssertFailure<NotFoundObjectResult, AnnotationDto>(
            controllerB.Update(IdA1, ValidRequest(SharedItem, "hijack B") with { Id = IdA1 }));
        await AssertFailure<NotFoundObjectResult, AnnotationDto>(controllerB.Delete(IdA1));

        var deletedA = AssertOk(await controllerA.Delete(IdA1));
        Assert.Equal(2, deletedA.Revision);
        Assert.NotNull(deletedA.DeletedAt);

        // Reopen the SQLite database from a new store/controller instance.
        var reopenedStore = new SqliteAnnotationStore(database.DatabasePath, clock.Now);
        var reopenedB = CreateController(reopenedStore, library, UserB);
        var bAfterReopen = Assert.Single(AssertOkList(await reopenedB.List(SharedItem.ToString("D"))));
        Assert.Equal("from B", bAfterReopen.Note);
        Assert.Equal(1, bAfterReopen.Revision);

        var reopenedA = CreateController(reopenedStore, library, UserA);
        Assert.Empty(AssertOkList(await reopenedA.List(SharedItem.ToString("D"))));
        var tombstones = AssertOkList(await reopenedA.List(SharedItem.ToString("D"), includeDeleted: true));
        Assert.Single(tombstones);
        Assert.NotNull(tombstones[0].DeletedAt);
    }

    [Fact]
    public async Task ItemAccess_IsEnforcedPerAuthenticatedUserForReadsWritesAndSync()
    {
        using var database = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(database.DatabasePath, clock.Now);
        var library = CreateLibrary((UserA, PrivateItemA), (UserA, SharedItem), (UserB, SharedItem));
        var controllerA = CreateController(store, library, UserA);
        var controllerB = CreateController(store, library, UserB);

        await controllerA.Upsert(ValidRequest(PrivateItemA, "private A"));

        await AssertFailure<ForbidResult, IReadOnlyList<AnnotationDto>>(
            controllerB.List(PrivateItemA.ToString("D")));
        await AssertFailure<ForbidResult, AnnotationDto>(
            controllerB.Upsert(ValidRequest(PrivateItemA, "intrusion") with { Id = "00000000-0000-0000-0000-000000000010" }));
        await AssertFailure<ForbidResult, SyncResponse>(controllerB.Sync(new SyncRequest
        {
            ItemId = PrivateItemA.ToString("D")
        }));
        await AssertFailure<ForbidResult, SyncResponse>(controllerB.Sync(new SyncRequest
        {
            Changes = new[] { ValidRequest(PrivateItemA, "intrusion") with { Id = "00000000-0000-0000-0000-000000000011" } }
        }));

        Assert.Single(AssertOkList(await controllerA.List(PrivateItemA.ToString("D"))));
    }

    [Fact]
    public async Task Upsert_IgnoresClientSuppliedUserIdAndNormalizesUuids()
    {
        using var database = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(database.DatabasePath, clock.Now);
        var library = CreateLibrary((UserA, SharedItem), (UserB, SharedItem));
        var controllerA = CreateController(store, library, UserA);

        var request = JsonSerializer.Deserialize<AnnotationUpsertRequest>(
            $$"""
            {
              "id": "{{IdA1.ToUpperInvariant()}}",
              "itemId": "{{SharedItem.ToString("D").ToUpperInvariant()}}",
              "kind": "bookmark",
              "format": "pdf",
              "userId": "{{UserB}}",
              "note": "claim wins"
            }
            """,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(request);

        var dto = AssertOk(await controllerA.Upsert(request));

        Assert.Equal(UserA, dto.UserId);
        Assert.Equal(IdA1, dto.Id);
        Assert.Equal(SharedItem.ToString("D"), dto.ItemId);
        Assert.NotNull(await store.GetByIdAsync(UserA, IdA1));
        Assert.Null(await store.GetByIdAsync(UserB, IdA1));
    }

    [Fact]
    public async Task Sync_RejectsOversizedBatchAndReturnsStructuredErrors()
    {
        using var database = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(database.DatabasePath, clock.Now);
        var library = CreateLibrary((UserA, SharedItem));
        var controller = CreateController(store, library, UserA);

        var changes = Enumerable.Range(0, AnnotationValidator.MaxChangesPerSync + 1)
            .Select(i => ValidRequest(SharedItem, "batch") with
            {
                Id = Guid.Parse($"00000000-0000-0000-0000-{i + 1:D12}").ToString("D")
            })
            .ToArray();
        var syncError = await AssertFailure<BadRequestObjectResult, SyncResponse>(
            controller.Sync(new SyncRequest { Changes = changes }));
        var syncBody = Assert.IsType<ApiErrorResponse>(syncError.Value);
        Assert.Equal("validation_error", syncBody.Code);
        Assert.Contains("changes", syncBody.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await store.ListAsync(UserA));

        var listError = await AssertFailure<BadRequestObjectResult, IReadOnlyList<AnnotationDto>>(
            controller.List("not-a-guid"));
        var listBody = Assert.IsType<ApiErrorResponse>(listError.Value);
        Assert.Equal("validation_error", listBody.Code);

        var missing = await AssertFailure<NotFoundObjectResult, AnnotationDto>(
            controller.Update("00000000-0000-0000-0000-0000000000ff", ValidRequest(SharedItem, "missing") with
            {
                Id = "00000000-0000-0000-0000-0000000000ff"
            }));
        var missingBody = Assert.IsType<ApiErrorResponse>(missing.Value);
        Assert.Equal("not_found", missingBody.Code);
    }

    private static AnnotationUpsertRequest ValidRequest(Guid itemId, string note) => new()
    {
        Id = IdA1,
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

    private static Mock<ILibraryManager> CreateLibrary(params (Guid UserId, Guid ItemId)[] access)
    {
        var library = new Mock<ILibraryManager>();
        library
            .Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>()))
            .Returns((Guid itemId, Guid userId) =>
                access.Contains((userId, itemId)) ? Mock.Of<BaseItem>() : null);
        return library;
    }

    private static AnnotationsController CreateController(
        IAnnotationStore store,
        Mock<ILibraryManager> library,
        Guid userId)
    {
        var controller = new AnnotationsController(
            store,
            library.Object,
            NullLogger<AnnotationsController>.Instance);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    new[] { new Claim("Jellyfin-UserId", userId.ToString("D")) },
                    "Test"))
            }
        };
        return controller;
    }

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
}
