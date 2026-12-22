using System.Reflection;
using System.Security.Claims;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class SyncStateControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void Controller_HasApiControllerAuthorizeAndExpectedRoute()
    {
        var type = typeof(SyncStateController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>(false));
        var route = type.GetCustomAttribute<RouteAttribute>(false)!;
        Assert.Equal("Jellybris/SyncState", route.Template);
        Assert.NotNull(typeof(SyncStateController)
            .GetMethod(nameof(SyncStateController.Get))!
            .GetCustomAttribute<HttpGetAttribute>(false));
    }

    [Fact]
    public async Task Get_ReturnsCurrentUsersEpochAndRequiresAuthentication()
    {
        using var database = new SqliteTestDatabase();
        var store = new SqliteAnnotationStore(database.DatabasePath);
        var controller = new SyncStateController(store);

        var anonymous = await controller.Get();
        Assert.IsType<UnauthorizedResult>(anonymous.Result);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("Jellyfin-UserId", UserA.ToString("D"))
                }, "Test"))
            }
        };

        var initial = Assert.IsType<OkObjectResult>((await controller.Get()).Result);
        var initialState = Assert.IsType<UserSyncStateDto>(initial.Value);
        Assert.Equal(UserA, initialState.UserId);
        Assert.Equal(0, initialState.DataEpoch);
        Assert.Null(initialState.WipedAt);

        await store.DeleteUserDataAsync(UserA, "all");
        var afterWipe = Assert.IsType<OkObjectResult>((await controller.Get()).Result);
        var wipedState = Assert.IsType<UserSyncStateDto>(afterWipe.Value);
        Assert.Equal(1, wipedState.DataEpoch);
        Assert.NotNull(wipedState.WipedAt);

        var other = await store.GetSyncStateAsync(UserB);
        Assert.Equal(0, other.DataEpoch);
    }
}
