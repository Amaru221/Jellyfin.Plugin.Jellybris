using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.Jellybris.Configuration;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class AdminUsersControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly string ItemA = Guid.NewGuid().ToString("D");
    private static readonly string ItemB = Guid.NewGuid().ToString("D");

    [Fact]
    public async Task Users_MergesJellyfinUsersAndDatabaseUsersWithCounts()
    {
        using var fixture = new Fixture();
        await fixture.SeedUserAsync(UserA, ItemA);
        await fixture.SeedAnnotationAsync(UserB, ItemB, "orphan");

        var user = new User("alice", "Default", "Default") { Id = UserA };
        var manager = new Mock<IUserManager>();
        manager.Setup(m => m.GetUsers()).Returns(new[] { user });
        manager.Setup(m => m.GetUserById(UserA)).Returns(user);
        var controller = fixture.CreateController(manager.Object);

        var list = AssertOk(await controller.GetUsers());
        Assert.Equal(2, list.Items.Count);
        var alice = list.Items.Single(item => item.UserId == UserA);
        Assert.Equal("alice", alice.UserName);
        Assert.Equal(1, alice.Counts.AnnotationsCount);
        Assert.Equal(1, alice.Counts.ReadingProgressCount);
        Assert.Equal(2, alice.Counts.ClientDataBlobsCount);
        Assert.Equal(1, alice.Counts.ReadingSessionsCount);
        Assert.Equal(1, alice.Counts.ActiveReadingSessionsCount);
        Assert.Equal(1, alice.Counts.FavoritesCount);
        var orphan = list.Items.Single(item => item.UserId == UserB);
        Assert.Equal(UserB.ToString("D"), orphan.UserName);
        Assert.Equal(1, orphan.Counts.AnnotationsCount);

        var detail = AssertOk(await controller.GetUserSummary(UserA.ToString("D")));
        Assert.Equal("alice", detail.User.UserName);
        Assert.Equal(1, detail.Statistics.TotalSessions);
    }

    [Fact]
    public async Task UserDataEndpoints_ReturnOnlyTheRequestedUser()
    {
        using var fixture = new Fixture();
        await fixture.SeedUserAsync(UserA, ItemA);
        await fixture.SeedUserAsync(UserB, ItemB);
        var controller = fixture.CreateController();

        var annotations = AssertOk(await controller.GetUserAnnotations(UserA.ToString("D")));
        Assert.Single(annotations);
        Assert.All(annotations, item => Assert.Equal(UserA, item.UserId));

        var progress = AssertOk(await controller.GetUserProgress(UserA.ToString("D")));
        Assert.Single(progress);
        Assert.Equal(ItemA, progress[0].ItemId);

        var favorites = AssertOk(await controller.GetUserFavorites(UserA.ToString("D")));
        Assert.Single(favorites);
        Assert.True(favorites[0].IsFavorite);

        var sessions = AssertOk(await controller.GetUserSessions(UserA.ToString("D")));
        Assert.Single(sessions);

        var blobs = AssertOk(await controller.GetUserBlobs(UserA.ToString("D")));
        Assert.Equal(2, blobs.Count);
        Assert.Contains(blobs, blob => blob.Kind == "achievements");
        Assert.Contains(blobs, blob => blob.Kind == "ratings");

        AssertValidationError(await controller.GetUserProgress("not-a-guid"));
        AssertValidationError(await controller.GetUserSummary("not-a-guid"));
    }

    [Fact]
    public async Task DeleteUserData_RemovesOnlyRequestedModuleAndUser()
    {
        using var fixture = new Fixture();
        await fixture.SeedUserAsync(UserA, ItemA);
        await fixture.SeedAnnotationAsync(UserA, ItemB, "second item");
        await fixture.SeedUserAsync(UserB, ItemB);
        var controller = fixture.CreateController();

        var itemDelete = AssertOk(await controller.DeleteUserData(
            UserA.ToString("D"),
            "annotations",
            ItemA));
        Assert.Equal(1, itemDelete.DeletedCount);
        var remainingA = await fixture.Store.ListUserAnnotationsAsync(UserA);
        Assert.Single(remainingA);
        Assert.Equal(ItemB, remainingA[0].ItemId);
        Assert.Single(await fixture.Store.ListUserAnnotationsAsync(UserB));

        var achievementDelete = AssertOk(await controller.DeleteUserData(
            UserA.ToString("D"),
            "achievements"));
        Assert.Equal(1, achievementDelete.DeletedCount);
        var blobs = await fixture.Store.ListUserBlobsAsync(UserA);
        Assert.Single(blobs);
        Assert.Equal(BlobsController.RatingsGlobalItemId.ToString("D"), blobs[0].ItemId);

        var stateBeforeAll = await fixture.Store.GetSyncStateAsync(UserA);
        Assert.Equal(0, stateBeforeAll.DataEpoch);
        Assert.Null(stateBeforeAll.WipedAt);

        var allDelete = AssertOk(await controller.DeleteUserData(
            UserA.ToString("D"),
            "all"));
        Assert.True(allDelete.DeletedCount >= 5);
        var stateAfterAll = await fixture.Store.GetSyncStateAsync(UserA);
        Assert.Equal(1, stateAfterAll.DataEpoch);
        Assert.NotNull(stateAfterAll.WipedAt);
        var stateB = await fixture.Store.GetSyncStateAsync(UserB);
        Assert.Equal(0, stateB.DataEpoch);
        var countsA = await fixture.Store.GetUserDataCountsAsync(UserA);
        Assert.Equal(0, countsA.AnnotationsCount);
        Assert.Equal(0, countsA.ReadingProgressCount);
        Assert.Equal(0, countsA.ClientDataBlobsCount);
        Assert.Equal(0, countsA.ReadingSessionsCount);
        Assert.Equal(0, countsA.FavoritesCount);
        var countsB = await fixture.Store.GetUserDataCountsAsync(UserB);
        Assert.Equal(1, countsB.AnnotationsCount);
        Assert.Equal(1, countsB.ReadingProgressCount);

        AssertValidationError(await controller.DeleteUserData(UserA.ToString("D"), "unknown"));
        AssertValidationError(await controller.DeleteUserData(UserA.ToString("D"), "all", ItemA));
        AssertValidationError(await controller.DeleteUserData("not-a-guid", "all"));
    }

    [Fact]
    public async Task AdminUi_ContainsUsersManagementSection()
    {
        using var fixture = new Fixture();
        var controller = fixture.CreateController();
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        var result = Assert.IsType<ContentResult>(controller.GetUi());
        Assert.Contains("Usuarios y datos", result.Content);
        Assert.Contains("jbUsersSection", result.Content);
        Assert.Contains("data-user-tab", result.Content);
        Assert.Contains("deleteUserModule", result.Content);
    }

    private static T AssertOk<T>(ActionResult<T> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsAssignableFrom<T>(ok.Value);
    }

    private static void AssertValidationError(ActionResult result)
    {
        var bad = Assert.IsType<BadRequestObjectResult>(result);
        var error = Assert.IsType<ApiErrorResponse>(bad.Value);
        Assert.Equal("validation_error", error.Code);
    }

    private static void AssertValidationError<T>(ActionResult<T> result)
    {
        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var error = Assert.IsType<ApiErrorResponse>(bad.Value);
        Assert.Equal("validation_error", error.Code);
    }

    private sealed class Fixture : IDisposable
    {
        private readonly SqliteTestDatabase _database = new();
        private PluginConfiguration _configuration = new();
        private readonly PluginConfigurationStore _configurationStore;

        public Fixture()
        {
            Store = new SqliteAnnotationStore(_database.DatabasePath);
            _configurationStore = new PluginConfigurationStore(
                () => _configuration,
                saved => _configuration = saved);
        }

        public SqliteAnnotationStore Store { get; }

        public AdminController CreateController(IUserManager? userManager = null) =>
            new(Store, _configurationStore, new PluginInfoService(), userManager);

        public async Task SeedAnnotationAsync(Guid userId, string itemId, string note)
        {
            await Store.UpsertAsync(new AnnotationRecord
            {
                Id = Guid.NewGuid().ToString("D"),
                UserId = userId,
                ItemId = itemId,
                Kind = AnnotationKind.Note,
                Format = "epub",
                Note = note,
                SelectedText = "text",
                Color = 0xFFFFEB3B,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }

        public async Task SeedUserAsync(Guid userId, string itemId)
        {
            await SeedAnnotationAsync(userId, itemId, "note");
            await Store.UpsertProgressAsync(new ReadingProgressRecord
            {
                UserId = userId,
                ItemId = itemId,
                Percentage = 42,
                LastReadAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
            await Store.UpsertBlobAsync(new ClientDataBlobRecord
            {
                UserId = userId,
                ItemId = BlobsController.AchievementsGlobalItemId.ToString("D"),
                Data = "{\"items\":[]}",
                DeviceId = "device",
                UpdatedAt = DateTime.UtcNow,
                ServerUpdatedAt = DateTime.UtcNow
            });
            await Store.UpsertBlobAsync(new ClientDataBlobRecord
            {
                UserId = userId,
                ItemId = BlobsController.RatingsGlobalItemId.ToString("D"),
                Data = "{}",
                DeviceId = "device",
                UpdatedAt = DateTime.UtcNow,
                ServerUpdatedAt = DateTime.UtcNow
            });
            await Store.UpsertFavoriteAsync(new FavoriteRecord
            {
                UserId = userId,
                ItemId = itemId,
                IsFavorite = true,
                DeviceId = "device",
                UpdatedAt = DateTime.UtcNow,
                ServerUpdatedAt = DateTime.UtcNow
            });
            await Store.StartSessionAsync(userId, itemId, "device");
        }

        public void Dispose() => _database.Dispose();
    }
}
