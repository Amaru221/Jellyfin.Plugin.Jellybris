using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ReadingStatisticsServiceTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string ItemA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ItemB = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
    private const string ItemC = "cccccccc-cccc-cccc-cccc-cccccccccccc";

    [Fact]
    public void Compute_EmptyDataReturnsZeroStatsAndThirtyZeroDays()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        var stats = ReadingStatisticsCalculator.Compute(
            Array.Empty<ReadingSessionRecord>(),
            0,
            now);

        Assert.Equal(0, stats.TotalReadingSeconds);
        Assert.Equal(0, stats.TotalSessions);
        Assert.Equal(0, stats.BooksFinished);
        Assert.Equal(0, stats.ActiveDays);
        Assert.Equal(0d, stats.DailyAverageSeconds);
        Assert.Equal(0, stats.CurrentStreakDays);
        Assert.Equal(0, stats.LongestStreakDays);
        Assert.Empty(stats.TimePerBook);
        Assert.Equal(30, stats.Last30Days.Count);
        Assert.Equal(new DateOnly(2026, 11, 17), stats.Last30Days[0].Date);
        Assert.Equal(new DateOnly(2026, 12, 16), stats.Last30Days[^1].Date);
        Assert.All(stats.Last30Days, day =>
        {
            Assert.Equal(0, day.ReadingSeconds);
            Assert.Equal(0, day.Sessions);
        });
    }

    [Fact]
    public void Compute_AggregatesTotalsDailyAverageStreaksLast30DaysAndTimePerBook()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var sessions = new[]
        {
            Ended(ItemB, new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc), 100),
            Ended(ItemB, new DateTime(2026, 12, 13, 9, 0, 0, DateTimeKind.Utc), 0),
            Ended(ItemA, new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc), 600),
            Ended(ItemA, new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc), 300),
            Ended(ItemB, new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc), 180),
            Active(
                ItemA,
                new DateTime(2026, 12, 16, 11, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 16, 11, 2, 0, DateTimeKind.Utc))
        };

        var stats = ReadingStatisticsCalculator.Compute(sessions, 2, now);

        Assert.Equal(1300, stats.TotalReadingSeconds);
        Assert.Equal(6, stats.TotalSessions);
        Assert.Equal(2, stats.BooksFinished);
        Assert.Equal(4, stats.ActiveDays);
        Assert.Equal(325d, stats.DailyAverageSeconds);
        Assert.Equal(3, stats.CurrentStreakDays);
        Assert.Equal(3, stats.LongestStreakDays);

        Assert.Equal(30, stats.Last30Days.Count);
        var byDate = stats.Last30Days.ToDictionary(day => day.Date);
        Assert.Equal(new DateOnly(2026, 11, 17), stats.Last30Days[0].Date);
        Assert.Equal(new DateOnly(2026, 12, 16), stats.Last30Days[^1].Date);
        Assert.Equal(100, byDate[new DateOnly(2026, 12, 10)].ReadingSeconds);
        Assert.Equal(1, byDate[new DateOnly(2026, 12, 10)].Sessions);
        Assert.Equal(0, byDate[new DateOnly(2026, 12, 13)].ReadingSeconds);
        Assert.Equal(1, byDate[new DateOnly(2026, 12, 13)].Sessions);
        Assert.Equal(600, byDate[new DateOnly(2026, 12, 14)].ReadingSeconds);
        Assert.Equal(300, byDate[new DateOnly(2026, 12, 15)].ReadingSeconds);
        Assert.Equal(300, byDate[new DateOnly(2026, 12, 16)].ReadingSeconds);
        Assert.Equal(2, byDate[new DateOnly(2026, 12, 16)].Sessions);

        Assert.Equal(2, stats.TimePerBook.Count);
        Assert.Equal(ItemA, stats.TimePerBook[0].ItemId);
        Assert.Equal(1020, stats.TimePerBook[0].ReadingSeconds);
        Assert.Equal(3, stats.TimePerBook[0].Sessions);
        Assert.Equal(ItemB, stats.TimePerBook[1].ItemId);
        Assert.Equal(280, stats.TimePerBook[1].ReadingSeconds);
        Assert.Equal(3, stats.TimePerBook[1].Sessions);
    }

    [Fact]
    public void Compute_CurrentStreakEndsYesterdayOrZeroWhenOlder()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var yesterdayAndBefore = new[]
        {
            Ended(ItemA, new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc), 60),
            Ended(ItemA, new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc), 60)
        };

        var yesterdayOnly = ReadingStatisticsCalculator.Compute(yesterdayAndBefore, 0, now);
        Assert.Equal(2, yesterdayOnly.CurrentStreakDays);
        Assert.Equal(2, yesterdayOnly.LongestStreakDays);

        var older = new[]
        {
            Ended(ItemA, new DateTime(2026, 12, 13, 9, 0, 0, DateTimeKind.Utc), 60),
            Ended(ItemA, new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc), 60)
        };
        var stale = ReadingStatisticsCalculator.Compute(older, 0, now);
        Assert.Equal(0, stale.CurrentStreakDays);
        Assert.Equal(2, stale.LongestStreakDays);

        var longestHistorical = new[]
        {
            Ended(ItemA, new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), 60),
            Ended(ItemA, new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc), 60),
            Ended(ItemA, new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc), 60),
            Ended(ItemA, new DateTime(2026, 12, 4, 9, 0, 0, DateTimeKind.Utc), 60),
            Ended(ItemA, new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc), 60),
            Ended(ItemA, new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc), 60)
        };
        var mixed = ReadingStatisticsCalculator.Compute(longestHistorical, 0, now);
        Assert.Equal(1, mixed.CurrentStreakDays);
        Assert.Equal(5, mixed.LongestStreakDays);
        Assert.Equal(6, mixed.ActiveDays);
        Assert.Equal(60d, mixed.DailyAverageSeconds);
    }

    [Fact]
    public void Compute_RoundsDailyAverageToTwoDecimals()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var sessions = new[]
        {
            Ended(ItemA, new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc), 50),
            Ended(ItemA, new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc), 30),
            Ended(ItemA, new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc), 20)
        };

        var stats = ReadingStatisticsCalculator.Compute(sessions, 0, now);

        Assert.Equal(100, stats.TotalReadingSeconds);
        Assert.Equal(3, stats.ActiveDays);
        Assert.Equal(33.33d, stats.DailyAverageSeconds);
    }

    [Fact]
    public async Task Service_IntegratesSessionsAndFinishedProgressWithUserIsolation()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 100,
            IsFinished = true,
            LastReadAt = clock.UtcNow
        });
        await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemB,
            Percentage = 50,
            IsFinished = false,
            LastReadAt = clock.UtcNow
        });
        await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserB,
            ItemId = ItemC,
            Percentage = 100,
            IsFinished = true,
            LastReadAt = clock.UtcNow
        });

        clock.UtcNow = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc);
        var session1 = await store.StartSessionAsync(UserA, ItemA, "device-a");
        clock.Advance(TimeSpan.FromMinutes(2));
        await store.EndSessionAsync(UserA, session1.Id);

        clock.UtcNow = new DateTime(2026, 12, 16, 8, 0, 0, DateTimeKind.Utc);
        var session2 = await store.StartSessionAsync(UserA, ItemA, "device-a");
        clock.Advance(TimeSpan.FromMinutes(3));
        await store.EndSessionAsync(UserA, session2.Id);

        clock.UtcNow = new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc);
        await store.StartSessionAsync(UserA, ItemB, "device-a");
        clock.Advance(TimeSpan.FromMinutes(1));
        var activeSession = (await store.ListSessionsAsync(UserA)).Single(s => s.Status == ReadingSessionStatus.Active);
        await store.HeartbeatSessionAsync(UserA, activeSession.Id);

        clock.UtcNow = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        await store.StartSessionAsync(UserB, ItemC, "device-b");
        clock.Advance(TimeSpan.FromMinutes(5));
        var userBSession = (await store.ListSessionsAsync(UserB)).Single();
        await store.EndSessionAsync(UserB, userBSession.Id);

        var service = new ReadingStatisticsService(store, store, clock.Now);
        var stats = await service.GetStatisticsAsync(UserA);

        Assert.Equal(360, stats.TotalReadingSeconds);
        Assert.Equal(3, stats.TotalSessions);
        Assert.Equal(1, stats.BooksFinished);
        Assert.Equal(2, stats.ActiveDays);
        Assert.Equal(180d, stats.DailyAverageSeconds);
        Assert.Equal(2, stats.CurrentStreakDays);
        Assert.Equal(2, stats.LongestStreakDays);
        Assert.Equal(120, stats.Last30Days.Single(d => d.Date == new DateOnly(2026, 12, 15)).ReadingSeconds);
        Assert.Equal(240, stats.Last30Days.Single(d => d.Date == new DateOnly(2026, 12, 16)).ReadingSeconds);
        Assert.Equal(2, stats.TimePerBook.Count);
        Assert.Equal(ItemA, stats.TimePerBook[0].ItemId);
        Assert.Equal(300, stats.TimePerBook[0].ReadingSeconds);
        Assert.Equal(ItemB, stats.TimePerBook[1].ItemId);
        Assert.Equal(60, stats.TimePerBook[1].ReadingSeconds);

        var userBStats = await service.GetStatisticsAsync(UserB);
        Assert.Equal(300, userBStats.TotalReadingSeconds);
        Assert.Equal(1, userBStats.TotalSessions);
        Assert.Equal(1, userBStats.BooksFinished);
        Assert.Equal(ItemC, Assert.Single(userBStats.TimePerBook).ItemId);
        Assert.Equal(1, userBStats.CurrentStreakDays);
        Assert.Equal(0, (await service.GetStatisticsAsync(Guid.NewGuid())).TotalReadingSeconds);
    }

    private static ReadingSessionRecord Ended(string itemId, DateTime startedAt, long durationSeconds) => new()
    {
        Id = Guid.NewGuid(),
        UserId = UserA,
        ItemId = itemId,
        DeviceId = "device",
        StartedAt = startedAt,
        LastActivityAt = startedAt.AddSeconds(durationSeconds),
        EndedAt = startedAt.AddSeconds(durationSeconds),
        DurationSeconds = durationSeconds,
        Status = ReadingSessionStatus.Ended
    };

    private static ReadingSessionRecord Active(string itemId, DateTime startedAt, DateTime lastActivityAt) => new()
    {
        Id = Guid.NewGuid(),
        UserId = UserA,
        ItemId = itemId,
        DeviceId = "device",
        StartedAt = startedAt,
        LastActivityAt = lastActivityAt,
        EndedAt = null,
        DurationSeconds = 0,
        Status = ReadingSessionStatus.Active
    };
}
