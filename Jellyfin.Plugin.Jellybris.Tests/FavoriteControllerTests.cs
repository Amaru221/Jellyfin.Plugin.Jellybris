using System.Reflection;
using System.Security.Claims;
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

public sealed class FavoriteControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AllowedItem = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid AllowedItem2 = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ForbiddenItem = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void Controller_HasApiControllerAuthorizeAndExpectedRoutes()
    {
        var type = typeof(FavoritesController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>(false));
        Assert.Equal("Jellybris/Favorites", type.GetCustomAttribute<RouteAttribute>(false)!.Template);
        Assert.Null(GetMethod(nameof(FavoritesController.List)).GetCustomAttribute<HttpGetAttribute>(false)!.Template);
        Assert.Equal("{itemId}", GetMethod(nameof(FavoritesController.Get)).GetCustomAttribute<HttpGetAttribute>(false)!.Template);
        Assert.Equal("{itemId}", GetMethod(nameof(FavoritesController.Put)).GetCustomAttribute<HttpPutAttribute>(false)!.Template);
        Assert.Equal("batch", GetMethod(nameof(FavoritesController.PutBatch)).GetCustomAttribute<HttpPutAttribute>(false)!.Template);
    }

    [Fact]
    public async Task Put_GetAndList_AreIsolatedPerUserAndKeepTombstones()
    {
        using var fixture = new Fixture();
        var controller = fixture.CreateController(UserA);
        var clientTime = fixture.Clock.UtcNow;

        var created = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new FavoriteUpdateRequest { IsFavorite = true, DeviceId = "device-a", UpdatedAt = clientTime }));
        Assert.Equal(UserA, created.UserId);
        Assert.Equal(AllowedItem.ToString("D"), created.ItemId);
        Assert.True(created.IsFavorite);
        Assert.Equal(clientTime, created.UpdatedAt);
        Assert.Equal(fixture.Clock.UtcNow, created.ServerUpdatedAt);
        Assert.Equal(1, created.Revision);

        var loaded = AssertOk(await controller.Get(AllowedItem.ToString("D")));
        Assert.Equal(created, loaded);
        Assert.Null(await fixture.Store.GetFavoriteAsync(UserB, AllowedItem.ToString("D")));

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var removed = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new FavoriteUpdateRequest { IsFavorite = false, DeviceId = "device-b", UpdatedAt = fixture.Clock.UtcNow }));
        Assert.False(removed.IsFavorite);
        Assert.Equal(2, removed.Revision);

        var list = AssertOk(await controller.List());
        var item = Assert.Single(list.Items);
        Assert.False(item.IsFavorite);
        Assert.Equal(AllowedItem.ToString("D"), item.ItemId);
    }

    [Fact]
    public async Task Put_Returns409WithServerStateWhenClientTimestampIsStale()
    {
        using var fixture = new Fixture();
        var controller = fixture.CreateController(UserA);
        var serverTime = fixture.Clock.UtcNow;
        var current = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new FavoriteUpdateRequest { IsFavorite = true, UpdatedAt = serverTime }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        var result = await controller.Put(
            AllowedItem.ToString("D"),
            new FavoriteUpdateRequest { IsFavorite = false, UpdatedAt = serverTime.AddMinutes(-5) });
        var conflict = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.Equal(current, Assert.IsType<FavoriteDto>(conflict.Value));

        var equal = AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new FavoriteUpdateRequest { IsFavorite = false, UpdatedAt = serverTime }));
        Assert.False(equal.IsFavorite);
        Assert.Equal(2, equal.Revision);
    }

    [Fact]
    public async Task GetAndPut_RejectUnauthenticatedInvalidAndForbiddenRequests()
    {
        using var fixture = new Fixture();
        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, FavoriteDto>(anonymous.Get(AllowedItem.ToString("D")));
        await AssertFailure<UnauthorizedResult, FavoriteDto>(
            anonymous.Put(AllowedItem.ToString("D"), new FavoriteUpdateRequest { IsFavorite = true }));

        var controller = fixture.CreateController(UserA);
        await AssertFailure<NotFoundObjectResult, FavoriteDto>(controller.Get(AllowedItem.ToString("D")));
        await AssertFailure<BadRequestObjectResult, FavoriteDto>(controller.Get("not-a-guid"));
        await AssertFailure<BadRequestObjectResult, FavoriteDto>(
            controller.Put("not-a-guid", new FavoriteUpdateRequest { IsFavorite = true }));
        await AssertFailure<BadRequestObjectResult, FavoriteDto>(controller.Put(AllowedItem.ToString("D"), null));
        await AssertFailure<ForbidResult, FavoriteDto>(
            controller.Put(ForbiddenItem.ToString("D"), new FavoriteUpdateRequest { IsFavorite = true }));
        await AssertFailure<BadRequestObjectResult, FavoriteDto>(controller.Put(
            AllowedItem.ToString("D"),
            new FavoriteUpdateRequest { IsFavorite = true, DeviceId = new string('x', 200) }));
        Assert.Null(await fixture.Store.GetFavoriteAsync(UserA, AllowedItem.ToString("D")));
    }

    [Fact]
    public async Task PutBatch_AppliesValidItemsAndReportsConflictsPerItem()
    {
        using var fixture = new Fixture();
        var controller = fixture.CreateController(UserA);
        var serverTime = fixture.Clock.UtcNow;
        AssertOk(await controller.Put(
            AllowedItem.ToString("D"),
            new FavoriteUpdateRequest { IsFavorite = true, UpdatedAt = serverTime }));
        fixture.Clock.Advance(TimeSpan.FromSeconds(30));

        var response = AssertOk(await controller.PutBatch(new FavoriteBatchRequest
        {
            Changes =
            [
                new FavoriteBatchEntry
                {
                    ItemId = AllowedItem.ToString("D"),
                    IsFavorite = false,
                    UpdatedAt = serverTime.AddMinutes(-5)
                },
                new FavoriteBatchEntry
                {
                    ItemId = AllowedItem2.ToString("D"),
                    IsFavorite = true,
                    DeviceId = "device-b",
                    UpdatedAt = fixture.Clock.UtcNow
                }
            ]
        }));

        Assert.Equal(1, response.Applied);
        Assert.Equal(1, response.Conflicts);
        Assert.Equal(2, response.Results.Count);
        Assert.True(response.Results[0].Conflict);
        Assert.True(response.Results[0].Favorite.IsFavorite);
        Assert.False(response.Results[1].Conflict);
        Assert.True(response.Results[1].Favorite.IsFavorite);
    }

    [Fact]
    public async Task PutBatch_ValidatesDuplicatesLimitAndForbiddenItems()
    {
        using var fixture = new Fixture();
        var controller = fixture.CreateController(UserA);

        await AssertFailure<BadRequestObjectResult, FavoriteBatchResponse>(
            controller.PutBatch(null));
        await AssertFailure<BadRequestObjectResult, FavoriteBatchResponse>(
            controller.PutBatch(new FavoriteBatchRequest
            {
                Changes =
                [
                    new FavoriteBatchEntry { ItemId = AllowedItem.ToString("D"), IsFavorite = true },
                    new FavoriteBatchEntry { ItemId = AllowedItem.ToString("D"), IsFavorite = false }
                ]
            }));
        await AssertFailure<ForbidResult, FavoriteBatchResponse>(
            controller.PutBatch(new FavoriteBatchRequest
            {
                Changes = [new FavoriteBatchEntry { ItemId = ForbiddenItem.ToString("D"), IsFavorite = true }]
            }));
    }

    private static MethodInfo GetMethod(string name) =>
        typeof(FavoritesController).GetMethod(name)!;

    private static T AssertOk<T>(ActionResult<T> result) => Assert.IsType<T>(Assert.IsType<OkObjectResult>(result.Result).Value);

    private static async Task AssertFailure<TResult, TValue>(Task<ActionResult<TValue>> task)
        where TResult : ActionResult
    {
        var result = await task;
        Assert.IsType<TResult>(result.Result);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteTestDatabase _database = new();
        private readonly Mock<ILibraryManager> _libraryManager = new();

        public Fixture()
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

        public FavoritesController CreateController(Guid? userId)
        {
            var controller = new FavoritesController(Store, _libraryManager.Object);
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
