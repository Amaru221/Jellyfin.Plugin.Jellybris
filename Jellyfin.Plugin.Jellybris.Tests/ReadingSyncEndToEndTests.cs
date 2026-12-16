using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

/// <summary>
/// End-to-end plugin scenarios with real SQLite: two devices for the same user
/// reconciling offline changes through 409 conflicts and strict isolation
/// between users.
/// </summary>
public sealed class ReadingSyncEndToEndTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ItemA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ItemB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

    [Fact]
    public async Task TwoDevicesReconcileOfflineProgressWith409AndUsersAreIsolated()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var library = CreateLibrary();

        var deviceAController = CreateProgressController(store, library, UserA);
        var deviceBController = CreateProgressController(store, library, UserA);
        var userBController = CreateProgressController(store, library, UserB);

        var t0 = clock.UtcNow;
        var first = AssertOk(await deviceAController.Put(
            ItemA.ToString("D"),
            NewProgressRequest(25, "device-a", t0)));

        clock.Advance(TimeSpan.FromMinutes(10));
        var later = clock.UtcNow;
        var second = AssertOk(await deviceBController.Put(
            ItemA.ToString("D"),
            NewProgressRequest(60, "device-b", later)));
        Assert.Equal(2, second.Revision);

        // Device A reconnects with an offline change made before device B's update.
        clock.Advance(TimeSpan.FromMinutes(1));
        var staleResult = await deviceAController.Put(
            ItemA.ToString("D"),
            NewProgressRequest(30, "device-a", t0.AddMinutes(5)));
        var conflict = Assert.IsType<ObjectResult>(staleResult.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var serverState = Assert.IsType<ReadingProgressDto>(conflict.Value);
        Assert.Equal(60, serverState.Percentage);
        Assert.Equal(2, serverState.Revision);
        Assert.Equal(second, serverState);
        Assert.Equal(60, AssertOk(await deviceAController.Get(ItemA.ToString("D"))).Percentage);

        // After client-side merge, device A retries with a newer lastReadAt and succeeds.
        var merged = AssertOk(await deviceAController.Put(
            ItemA.ToString("D"),
            NewProgressRequest(60, "device-a", clock.UtcNow)));
        Assert.Equal(3, merged.Revision);
        Assert.Equal(60, merged.Percentage);
        Assert.Equal(60, AssertOk(await deviceBController.Get(ItemA.ToString("D"))).Percentage);

        // Another user neither sees nor mutates user A's progress.
        var otherGet = await userBController.Get(ItemA.ToString("D"));
        var notFound = Assert.IsType<NotFoundObjectResult>(otherGet.Result);
        Assert.Equal("not_found", Assert.IsType<ApiErrorResponse>(notFound.Value).Code);

        var otherPut = AssertOk(await userBController.Put(
            ItemA.ToString("D"),
            NewProgressRequest(10, "device-other", later)));
        Assert.Equal(1, otherPut.Revision);
        Assert.Equal(60, AssertOk(await deviceAController.Get(ItemA.ToString("D"))).Percentage);
        Assert.Equal(10, AssertOk(await userBController.Get(ItemA.ToString("D"))).Percentage);
        Assert.Equal(1, first.Revision);
    }

    [Fact]
    public async Task BlobsSessionsAndStatisticsWorkAcrossDevicesWithIsolation()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var library = CreateLibrary();

        var deviceA = CreateBlobsController(store, library, UserA);
        var deviceB = CreateBlobsController(store, library, UserA);
        var userBBlobs = CreateBlobsController(store, library, UserB);

        var t0 = clock.UtcNow;
        AssertOk(await deviceA.Put(ItemA.ToString("D"), new ClientDataBlobUpdateRequest
        {
            Data = JsonDocument.Parse("""{"theme":"dark","local":1}""").RootElement.Clone(),
            DeviceId = "device-a",
            UpdatedAt = t0
        }));

        clock.Advance(TimeSpan.FromMinutes(1));
        var newer = AssertOk(await deviceB.Put(ItemA.ToString("D"), new ClientDataBlobUpdateRequest
        {
            Data = JsonDocument.Parse("""{"theme":"sepia","server":2}""").RootElement.Clone(),
            DeviceId = "device-b",
            UpdatedAt = clock.UtcNow
        }));
        Assert.Equal(2, newer.Revision);

        var staleBlob = await deviceA.Put(ItemA.ToString("D"), new ClientDataBlobUpdateRequest
        {
            Data = JsonDocument.Parse("""{"theme":"stale"}""").RootElement.Clone(),
            DeviceId = "device-a",
            UpdatedAt = t0.AddMinutes(-1)
        });
        var blobConflict = Assert.IsType<ObjectResult>(staleBlob.Result);
        Assert.Equal(StatusCodes.Status409Conflict, blobConflict.StatusCode);
        Assert.Equal("sepia", Assert.IsType<ClientDataBlobDto>(blobConflict.Value).Data.GetProperty("theme").GetString());
        Assert.IsType<NotFoundObjectResult>((await userBBlobs.Get(ItemA.ToString("D"))).Result);

        // Reading sessions: start, heartbeat and end from one device.
        var sessions = CreateSessionsController(store, library, UserA);
        var started = AssertOk(await sessions.Start(new StartReadingSessionRequest
        {
            ItemId = ItemA.ToString("D"),
            DeviceId = "device-a"
        }));
        clock.Advance(TimeSpan.FromMinutes(2));
        var beat = AssertOk(await sessions.Heartbeat(started.SessionId.ToString("D")));
        Assert.Equal(started.StartedAt, beat.StartedAt);
        Assert.Equal(clock.UtcNow, beat.LastActivityAt);
        clock.Advance(TimeSpan.FromMinutes(3));
        var ended = AssertOk(await sessions.End(started.SessionId.ToString("D")));
        Assert.Equal("ended", ended.Status);
        Assert.Equal(300, ended.DurationSeconds);

        AssertOk(await CreateProgressController(store, library, UserA).Put(
            ItemA.ToString("D"),
            NewProgressRequest(100, "device-a", clock.UtcNow) with { IsFinished = true }));

        var statistics = new ReadingStatisticsService(store, store, clock.Now);
        var statsA = await statistics.GetStatisticsAsync(UserA);
        Assert.Equal(300, statsA.TotalReadingSeconds);
        Assert.Equal(1, statsA.TotalSessions);
        Assert.Equal(1, statsA.BooksFinished);
        Assert.Equal(1, statsA.ActiveDays);
        Assert.Equal(1, statsA.CurrentStreakDays);
        Assert.Equal(ItemA.ToString("D"), Assert.Single(statsA.TimePerBook).ItemId);

        var statsB = await statistics.GetStatisticsAsync(UserB);
        Assert.Equal(0, statsB.TotalReadingSeconds);
        Assert.Equal(0, statsB.TotalSessions);
        Assert.Equal(0, statsB.BooksFinished);
        Assert.Empty(statsB.TimePerBook);
    }

    private static ILibraryManager CreateLibrary()
    {
        var allowed = new HashSet<Guid> { ItemA, ItemB };
        var library = new Mock<ILibraryManager>();
        library
            .Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>()))
            .Returns((Guid itemId, Guid _) => allowed.Contains(itemId) ? Mock.Of<BaseItem>() : null);
        return library.Object;
    }

    private static ProgressController CreateProgressController(
        IReadingProgressStore store,
        ILibraryManager library,
        Guid userId) =>
        WithUser(new ProgressController(store, library), userId);

    private static BlobsController CreateBlobsController(
        IClientDataBlobStore store,
        ILibraryManager library,
        Guid userId) =>
        WithUser(new BlobsController(store, library), userId);

    private static SessionsController CreateSessionsController(
        IReadingSessionStore store,
        ILibraryManager library,
        Guid userId) =>
        WithUser(new SessionsController(store, library), userId);

    private static T WithUser<T>(T controller, Guid userId) where T : ControllerBase
    {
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

    private static ReadingProgressUpdateRequest NewProgressRequest(
        double percentage,
        string deviceId,
        DateTime lastReadAt) => new()
        {
            Percentage = percentage,
            Position = $"cfi-{percentage}",
            CurrentPage = (int)percentage,
            TotalPages = 100,
            DeviceId = deviceId,
            LastReadAt = lastReadAt
        };

    private static T AssertOk<T>(ActionResult<T> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsType<T>(ok.Value);
    }

}
