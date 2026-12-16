using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Controllers;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ReadingStatisticsControllerTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string ItemA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ItemC = "cccccccc-cccc-cccc-cccc-cccccccccccc";

    [Fact]
    public void Controller_HasApiControllerAuthorizeReadOnlyRoute()
    {
        var type = typeof(StatisticsController);
        Assert.NotNull(type.GetCustomAttribute<ApiControllerAttribute>(false));
        Assert.NotNull(type.GetCustomAttribute<AuthorizeAttribute>(false));
        Assert.Equal("Jellybris/Statistics", type.GetCustomAttribute<RouteAttribute>(false)!.Template);

        var get = typeof(StatisticsController)
            .GetMethod(nameof(StatisticsController.Get))!
            .GetCustomAttribute<HttpGetAttribute>(false);
        Assert.NotNull(get);
        Assert.Null(typeof(StatisticsController)
            .GetMethod(nameof(StatisticsController.Get))!
            .GetCustomAttribute<HttpPostAttribute>(false));
    }

    [Fact]
    public async Task Get_RejectsMissingAuthentication()
    {
        using var fixture = new ControllerFixture();
        var controller = fixture.CreateController(null);

        var result = await controller.Get();

        Assert.IsType<UnauthorizedResult>(result.Result);
    }

    [Fact]
    public async Task Get_ReturnsOnlyAuthenticatedUsersStatistics()
    {
        using var fixture = new ControllerFixture();
        await fixture.Store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 100,
            IsFinished = true,
            LastReadAt = fixture.Clock.UtcNow
        });
        await fixture.Store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserB,
            ItemId = ItemC,
            Percentage = 100,
            IsFinished = true,
            LastReadAt = fixture.Clock.UtcNow
        });

        fixture.Clock.UtcNow = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var sessionA = await fixture.Store.StartSessionAsync(UserA, ItemA, "device-a");
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await fixture.Store.EndSessionAsync(UserA, sessionA.Id);

        fixture.Clock.UtcNow = new DateTime(2026, 12, 15, 11, 0, 0, DateTimeKind.Utc);
        var sessionB = await fixture.Store.StartSessionAsync(UserB, ItemC, "device-b");
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        await fixture.Store.EndSessionAsync(UserB, sessionB.Id);

        fixture.Clock.UtcNow = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        var userAController = fixture.CreateController(UserA);
        var statsA = AssertOk(await userAController.Get());
        Assert.Equal(120, statsA.TotalReadingSeconds);
        Assert.Equal(1, statsA.TotalSessions);
        Assert.Equal(1, statsA.BooksFinished);
        Assert.Equal(1, statsA.ActiveDays);
        Assert.Equal(120d, statsA.DailyAverageSeconds);
        Assert.Equal(1, statsA.CurrentStreakDays);
        Assert.Equal(1, statsA.LongestStreakDays);
        Assert.Equal(30, statsA.Last30Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 16), statsA.Last30Days[^1].Date);
        Assert.Equal(120, statsA.Last30Days.Single(d => d.Date == new DateOnly(2026, 12, 15)).ReadingSeconds);
        var bookA = Assert.Single(statsA.TimePerBook);
        Assert.Equal(ItemA, bookA.ItemId);
        Assert.Equal(120, bookA.ReadingSeconds);

        var userBController = fixture.CreateControllerWithNameIdentifier(UserB);
        var statsB = AssertOk(await userBController.Get());
        Assert.Equal(300, statsB.TotalReadingSeconds);
        Assert.Equal(1, statsB.TotalSessions);
        Assert.Equal(1, statsB.BooksFinished);
        Assert.Equal(ItemC, Assert.Single(statsB.TimePerBook).ItemId);
        Assert.DoesNotContain(statsB.TimePerBook, entry => entry.ItemId == ItemA);
    }

    [Fact]
    public void StatisticsDtos_SerializeWithCamelCaseContractAndIsoDates()
    {
        var dto = new ReadingStatisticsDto
        {
            TotalReadingSeconds = 1300,
            TotalSessions = 6,
            BooksFinished = 2,
            ActiveDays = 4,
            DailyAverageSeconds = 325,
            CurrentStreakDays = 3,
            LongestStreakDays = 5,
            Last30Days = new[]
            {
                new DailyReadingStatisticsDto
                {
                    Date = new DateOnly(2026, 12, 16),
                    ReadingSeconds = 300,
                    Sessions = 2
                }
            },
            TimePerBook = new[]
            {
                new BookReadingTimeDto
                {
                    ItemId = ItemA,
                    ReadingSeconds = 1020,
                    Sessions = 3
                }
            }
        };

        var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var document = JsonDocument.Parse(json);
        foreach (var property in new[]
        {
            "totalReadingSeconds", "totalSessions", "booksFinished", "activeDays",
            "dailyAverageSeconds", "currentStreakDays", "longestStreakDays",
            "last30Days", "timePerBook"
        })
        {
            Assert.True(document.RootElement.TryGetProperty(property, out _), property);
        }

        Assert.Equal(1300, document.RootElement.GetProperty("totalReadingSeconds").GetInt64());
        Assert.Equal(325d, document.RootElement.GetProperty("dailyAverageSeconds").GetDouble());
        var day = document.RootElement.GetProperty("last30Days")[0];
        Assert.Equal("2026-12-16", day.GetProperty("date").GetString());
        Assert.Equal(300, day.GetProperty("readingSeconds").GetInt64());
        Assert.Equal(2, day.GetProperty("sessions").GetInt32());
        var book = document.RootElement.GetProperty("timePerBook")[0];
        Assert.Equal(ItemA, book.GetProperty("itemId").GetString());
        Assert.Equal(1020, book.GetProperty("readingSeconds").GetInt64());
        Assert.Equal(3, book.GetProperty("sessions").GetInt32());
    }

    private static T AssertOk<T>(ActionResult<T> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return Assert.IsType<T>(ok.Value);
    }

    private sealed class ControllerFixture : IDisposable
    {
        private readonly SqliteTestDatabase _database = new();

        public ControllerFixture()
        {
            Clock = new TestClock();
            Store = new SqliteAnnotationStore(_database.DatabasePath, Clock.Now);
            Service = new ReadingStatisticsService(Store, Store, Clock.Now);
        }

        public TestClock Clock { get; }

        public SqliteAnnotationStore Store { get; }

        public ReadingStatisticsService Service { get; }

        public StatisticsController CreateController(Guid? userId) =>
            CreateController(userId is null
                ? Array.Empty<Claim>()
                : new[] { new Claim("Jellyfin-UserId", userId.Value.ToString("D")) });

        public StatisticsController CreateControllerWithNameIdentifier(Guid userId) =>
            CreateController(new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString("D")) });

        private StatisticsController CreateController(IEnumerable<Claim> claims)
        {
            var controller = new StatisticsController(Service);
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
