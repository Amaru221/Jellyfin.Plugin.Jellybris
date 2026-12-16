using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Aggregates reading sessions and finished-book counts into the statistics
/// returned by the plugin API.
/// </summary>
public static class ReadingStatisticsCalculator
{
    /// <summary>
    /// Number of UTC calendar days included in <see cref="ReadingStatisticsDto.Last30Days"/>.
    /// </summary>
    public const int LastDaysWindow = 30;

    /// <summary>
    /// Computes per-user reading statistics.
    /// </summary>
    /// <param name="sessions">All sessions owned by the user.</param>
    /// <param name="booksFinished">Number of items marked as finished.</param>
    /// <param name="nowUtc">Current server timestamp (local values are converted to UTC).</param>
    /// <returns>Aggregated reading statistics.</returns>
    public static ReadingStatisticsDto Compute(
        IReadOnlyList<ReadingSessionRecord> sessions,
        int booksFinished,
        DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        var now = EnsureUtc(nowUtc);
        var today = DateOnly.FromDateTime(now);

        long totalSeconds = 0;
        var dailySeconds = new Dictionary<DateOnly, long>();
        var dailySessions = new Dictionary<DateOnly, int>();
        var bookSeconds = new Dictionary<string, long>(StringComparer.Ordinal);
        var bookSessions = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var session in sessions)
        {
            var seconds = EffectiveSeconds(session);
            var date = DateOnly.FromDateTime(EnsureUtc(session.StartedAt));
            var itemId = session.ItemId;

            totalSeconds += seconds;
            dailySeconds[date] = dailySeconds.GetValueOrDefault(date) + seconds;
            dailySessions[date] = dailySessions.GetValueOrDefault(date) + 1;
            bookSeconds[itemId] = bookSeconds.GetValueOrDefault(itemId) + seconds;
            bookSessions[itemId] = bookSessions.GetValueOrDefault(itemId) + 1;
        }

        var activeDates = dailySeconds
            .Where(pair => pair.Value > 0)
            .Select(pair => pair.Key)
            .OrderBy(date => date)
            .ToList();
        var activeDateSet = activeDates.ToHashSet();

        var longestStreak = ComputeLongestStreak(activeDates);
        var currentStreak = ComputeCurrentStreak(activeDateSet, today);
        var dailyAverage = activeDates.Count == 0
            ? 0d
            : Math.Round((double)totalSeconds / activeDates.Count, 2, MidpointRounding.AwayFromZero);

        var firstDay = today.AddDays(-(LastDaysWindow - 1));
        var last30Days = new List<DailyReadingStatisticsDto>(LastDaysWindow);
        for (var offset = 0; offset < LastDaysWindow; offset++)
        {
            var date = firstDay.AddDays(offset);
            last30Days.Add(new DailyReadingStatisticsDto
            {
                Date = date,
                ReadingSeconds = dailySeconds.GetValueOrDefault(date),
                Sessions = dailySessions.GetValueOrDefault(date)
            });
        }

        var timePerBook = bookSeconds
            .Select(pair => new BookReadingTimeDto
            {
                ItemId = pair.Key,
                ReadingSeconds = pair.Value,
                Sessions = bookSessions[pair.Key]
            })
            .OrderByDescending(entry => entry.ReadingSeconds)
            .ThenBy(entry => entry.ItemId, StringComparer.Ordinal)
            .ToList();

        return new ReadingStatisticsDto
        {
            TotalReadingSeconds = totalSeconds,
            TotalSessions = sessions.Count,
            BooksFinished = booksFinished,
            ActiveDays = activeDates.Count,
            DailyAverageSeconds = dailyAverage,
            CurrentStreakDays = currentStreak,
            LongestStreakDays = longestStreak,
            Last30Days = last30Days,
            TimePerBook = timePerBook
        };
    }

    private static long EffectiveSeconds(ReadingSessionRecord session)
    {
        if (session.Status == ReadingSessionStatus.Active)
        {
            return ComputeDurationSeconds(session.StartedAt, session.LastActivityAt);
        }

        return Math.Max(0L, session.DurationSeconds);
    }

    private static long ComputeDurationSeconds(DateTime startedAt, DateTime lastActivityAt) =>
        (long)Math.Max(0d, (EnsureUtc(lastActivityAt) - EnsureUtc(startedAt)).TotalSeconds);

    private static int ComputeLongestStreak(IReadOnlyList<DateOnly> orderedActiveDates)
    {
        var longest = 0;
        var run = 0;
        DateOnly? previous = null;
        foreach (var date in orderedActiveDates)
        {
            run = previous is not null && date == previous.Value.AddDays(1) ? run + 1 : 1;
            if (run > longest)
            {
                longest = run;
            }

            previous = date;
        }

        return longest;
    }

    private static int ComputeCurrentStreak(HashSet<DateOnly> activeDates, DateOnly today)
    {
        DateOnly cursor;
        if (activeDates.Contains(today))
        {
            cursor = today;
        }
        else if (activeDates.Contains(today.AddDays(-1)))
        {
            cursor = today.AddDays(-1);
        }
        else
        {
            return 0;
        }

        var streak = 0;
        while (activeDates.Contains(cursor))
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }

        return streak;
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
