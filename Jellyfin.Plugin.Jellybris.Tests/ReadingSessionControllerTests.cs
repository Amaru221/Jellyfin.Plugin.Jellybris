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

public sealed class ReadingSessionControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid AllowedItem = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid AllowedItem2 = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ForbiddenItem = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void Controller_HasApiControllerAuthorizeAndExpectedRoutes()
    {
        var type = typeof(SessionsController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>(false));
        var route = type.GetCustomAttribute<RouteAttribute>(false)!;
        Assert.Equal("Jellybris/Sessions", route.Template);

        var start = GetMethod(nameof(SessionsController.Start)).GetCustomAttribute<HttpPostAttribute>(false)!;
        Assert.Equal("start", start.Template);
        var heartbeat = GetMethod(nameof(SessionsController.Heartbeat))
            .GetCustomAttribute<HttpPostAttribute>(false)!;
        Assert.Equal("{sessionId}/heartbeat", heartbeat.Template);
        var end = GetMethod(nameof(SessionsController.End)).GetCustomAttribute<HttpPostAttribute>(false)!;
        Assert.Equal("{sessionId}/end", end.Template);
    }

    [Fact]
    public async Task Start_CreatesActiveSessionWithUserFromClaimsAndNormalizedItem()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);

        var session = AssertOk(await controller.Start(new StartReadingSessionRequest
        {
            ItemId = $" {AllowedItem.ToString("D").ToUpperInvariant()} ",
            DeviceId = " device-a "
        }));

        Assert.NotEqual(Guid.Empty, session.SessionId);
        Assert.Equal(UserA, session.UserId);
        Assert.Equal(AllowedItem.ToString("D"), session.ItemId);
        Assert.Equal("device-a", session.DeviceId);
        Assert.Equal(fixture.Clock.UtcNow, session.StartedAt);
        Assert.Equal(fixture.Clock.UtcNow, session.LastActivityAt);
        Assert.Null(session.EndedAt);
        Assert.Equal(0, session.DurationSeconds);
        Assert.Equal("active", session.Status);

        var stored = await fixture.Store.GetSessionAsync(UserA, session.SessionId);
        Assert.NotNull(stored);
        Assert.Equal(AllowedItem.ToString("D"), stored.ItemId);
        Assert.Equal("device-a", stored.DeviceId);
        Assert.Null(await fixture.Store.GetSessionAsync(UserB, session.SessionId));
    }

    [Fact]
    public async Task Start_RejectsMissingAuthenticationInvalidPayloadAndForbiddenItem()
    {
        using var fixture = new ControllerFixture();

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, ReadingSessionDto>(
            anonymous.Start(new StartReadingSessionRequest { ItemId = AllowedItem.ToString("D") }));

        var controller = fixture.CreateController(UserA);
        var nullBody = await AssertFailure<BadRequestObjectResult, ReadingSessionDto>(controller.Start(null));
        var error = Assert.IsType<ApiErrorResponse>(nullBody.Value);
        Assert.Equal("validation_error", error.Code);

        await AssertFailure<BadRequestObjectResult, ReadingSessionDto>(
            controller.Start(new StartReadingSessionRequest { ItemId = "not-a-guid" }));
        await AssertFailure<BadRequestObjectResult, ReadingSessionDto>(
            controller.Start(new StartReadingSessionRequest { ItemId = Guid.Empty.ToString("D") }));
        await AssertFailure<BadRequestObjectResult, ReadingSessionDto>(
            controller.Start(new StartReadingSessionRequest
            {
                ItemId = AllowedItem.ToString("D"),
                DeviceId = "bad\u0001device"
            }));
        await AssertFailure<ForbidResult, ReadingSessionDto>(
            controller.Start(new StartReadingSessionRequest { ItemId = ForbiddenItem.ToString("D") }));
    }

    [Fact]
    public async Task Heartbeat_UpdatesActivityAndConflictsWhenSessionClosed()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var started = AssertOk(await controller.Start(new StartReadingSessionRequest
        {
            ItemId = AllowedItem.ToString("D"),
            DeviceId = "device-a"
        }));

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        var heartbeat = AssertOk(await controller.Heartbeat(started.SessionId.ToString("D")));
        Assert.Equal(started.SessionId, heartbeat.SessionId);
        Assert.Equal(started.StartedAt, heartbeat.StartedAt);
        Assert.Equal(fixture.Clock.UtcNow, heartbeat.LastActivityAt);
        Assert.Null(heartbeat.EndedAt);
        Assert.Equal(0, heartbeat.DurationSeconds);
        Assert.Equal("active", heartbeat.Status);

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        var ended = AssertOk(await controller.End(started.SessionId.ToString("D")));
        Assert.Equal("ended", ended.Status);
        Assert.Equal(fixture.Clock.UtcNow, ended.EndedAt);
        Assert.Equal(240, ended.DurationSeconds);

        var conflictResult = await controller.Heartbeat(started.SessionId.ToString("D"));
        var conflict = Assert.IsType<ObjectResult>(conflictResult.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var conflictDto = Assert.IsType<ReadingSessionDto>(conflict.Value);
        Assert.Equal(ended.SessionId, conflictDto.SessionId);
        Assert.Equal("ended", conflictDto.Status);
        Assert.Equal(ended.EndedAt, conflictDto.EndedAt);

        var second = AssertOk(await controller.Start(new StartReadingSessionRequest
        {
            ItemId = AllowedItem2.ToString("D")
        }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await fixture.Store.CloseInactiveSessionsAsync(TimeSpan.FromMinutes(1)));
        var timedOutResult = await controller.Heartbeat(second.SessionId.ToString("D"));
        var timedOutConflict = Assert.IsType<ObjectResult>(timedOutResult.Result);
        Assert.Equal(StatusCodes.Status409Conflict, timedOutConflict.StatusCode);
        var timedOutDto = Assert.IsType<ReadingSessionDto>(timedOutConflict.Value);
        Assert.Equal("timed_out", timedOutDto.Status);
        Assert.NotNull(timedOutDto.EndedAt);
    }

    [Fact]
    public async Task Heartbeat_RejectsAuthenticationInvalidSessionIdUnknownAndOtherUser()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var started = AssertOk(await controller.Start(new StartReadingSessionRequest
        {
            ItemId = AllowedItem.ToString("D")
        }));

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, ReadingSessionDto>(
            anonymous.Heartbeat(started.SessionId.ToString("D")));

        await AssertFailure<BadRequestObjectResult, ReadingSessionDto>(controller.Heartbeat("not-a-guid"));
        await AssertFailure<BadRequestObjectResult, ReadingSessionDto>(
            controller.Heartbeat(Guid.Empty.ToString("D")));

        var missing = await AssertFailure<NotFoundObjectResult, ReadingSessionDto>(
            controller.Heartbeat(Guid.NewGuid().ToString("D")));
        Assert.Equal("not_found", Assert.IsType<ApiErrorResponse>(missing.Value).Code);

        var otherUser = fixture.CreateController(UserB);
        var otherResult = await AssertFailure<NotFoundObjectResult, ReadingSessionDto>(
            otherUser.Heartbeat(started.SessionId.ToString("D")));
        Assert.Equal("not_found", Assert.IsType<ApiErrorResponse>(otherResult.Value).Code);

        fixture.SetAllowed(AllowedItem, false);
        await AssertFailure<ForbidResult, ReadingSessionDto>(
            controller.Heartbeat(started.SessionId.ToString("D")));
    }

    [Fact]
    public async Task End_IsIdempotentAndRejectsAuthenticationInvalidIdAndOtherUser()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(UserA);
        var started = AssertOk(await controller.Start(new StartReadingSessionRequest
        {
            ItemId = AllowedItem.ToString("D"),
            DeviceId = "device-a"
        }));
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));

        var ended = AssertOk(await controller.End(started.SessionId.ToString("D")));
        Assert.Equal("ended", ended.Status);
        Assert.Equal(fixture.Clock.UtcNow, ended.EndedAt);
        Assert.Equal(300, ended.DurationSeconds);

        fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        var repeated = AssertOk(await controller.End(started.SessionId.ToString("D")));
        Assert.Equal(ended, repeated);

        var anonymous = fixture.CreateController(null);
        await AssertFailure<UnauthorizedResult, ReadingSessionDto>(
            anonymous.End(started.SessionId.ToString("D")));
        await AssertFailure<BadRequestObjectResult, ReadingSessionDto>(controller.End("not-a-guid"));

        var missing = await AssertFailure<NotFoundObjectResult, ReadingSessionDto>(
            controller.End(Guid.NewGuid().ToString("D")));
        Assert.Equal("not_found", Assert.IsType<ApiErrorResponse>(missing.Value).Code);

        var otherUser = fixture.CreateController(UserB);
        await AssertFailure<NotFoundObjectResult, ReadingSessionDto>(
            otherUser.End(started.SessionId.ToString("D")));

        var second = AssertOk(await controller.Start(new StartReadingSessionRequest
        {
            ItemId = AllowedItem2.ToString("D")
        }));
        fixture.SetAllowed(AllowedItem2, false);
        await AssertFailure<ForbidResult, ReadingSessionDto>(
            controller.End(second.SessionId.ToString("D")));
        var stored = await fixture.Store.GetSessionAsync(UserA, second.SessionId);
        Assert.Equal(ReadingSessionStatus.Active, stored!.Status);

        fixture.SetAllowed(AllowedItem2, true);
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await fixture.Store.CloseInactiveSessionsAsync(TimeSpan.FromMinutes(1)));
        var timedOutEnd = AssertOk(await controller.End(second.SessionId.ToString("D")));
        Assert.Equal("timed_out", timedOutEnd.Status);
        Assert.NotNull(timedOutEnd.EndedAt);
    }

    [Fact]
    public void SessionDtos_SerializeWithCamelCaseContractAndLowercaseStatus()
    {
        var dto = new ReadingSessionDto
        {
            SessionId = Guid.Parse("99999999-9999-9999-9999-999999999999"),
            UserId = UserA,
            ItemId = AllowedItem.ToString("D"),
            DeviceId = "device-a",
            StartedAt = DateTime.UtcNow,
            LastActivityAt = DateTime.UtcNow,
            EndedAt = DateTime.UtcNow,
            DurationSeconds = 120,
            Status = ReadingSessionDto.ToContractStatus(ReadingSessionStatus.TimedOut)
        };
        var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        foreach (var property in new[]
        {
            "sessionId", "userId", "itemId", "deviceId", "startedAt",
            "lastActivityAt", "endedAt", "durationSeconds", "status"
        })
        {
            Assert.True(document.RootElement.TryGetProperty(property, out _), property);
        }

        Assert.Equal(dto.SessionId, document.RootElement.GetProperty("sessionId").GetGuid());
        Assert.Equal("timed_out", document.RootElement.GetProperty("status").GetString());
        Assert.Equal(120, document.RootElement.GetProperty("durationSeconds").GetInt64());

        var request = JsonSerializer.Deserialize<StartReadingSessionRequest>(
            """
            {
              "itemId": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
              "deviceId": "phone-1"
            }
            """,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(request);
        Assert.Equal(AllowedItem.ToString("D"), request.ItemId);
        Assert.Equal("phone-1", request.DeviceId);
    }

    private static MethodInfo GetMethod(string name) =>
        typeof(SessionsController)
            .GetMethods()
            .Single(m => m.Name == name && m.IsPublic);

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
        private readonly HashSet<Guid> _allowedItems = new() { AllowedItem, AllowedItem2 };

        public ControllerFixture()
        {
            Clock = new TestClock();
            Store = new SqliteAnnotationStore(_database.DatabasePath, Clock.Now);
            _libraryManager
                .Setup(m => m.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<Guid>()))
                .Returns((Guid itemId, Guid _) => _allowedItems.Contains(itemId)
                    ? Mock.Of<BaseItem>()
                    : null);
        }

        public TestClock Clock { get; }

        public SqliteAnnotationStore Store { get; }

        public void SetAllowed(Guid itemId, bool allowed)
        {
            if (allowed)
            {
                _allowedItems.Add(itemId);
            }
            else
            {
                _allowedItems.Remove(itemId);
            }
        }

        public SessionsController CreateController(Guid? userId)
        {
            var controller = new SessionsController(Store, _libraryManager.Object);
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
