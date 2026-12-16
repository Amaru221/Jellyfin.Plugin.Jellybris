using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Reading activity aggregated for one UTC calendar day.
/// </summary>
public sealed record DailyReadingStatisticsDto
{
    /// <summary>
    /// Gets the UTC calendar date.
    /// </summary>
    [JsonPropertyName("date")]
    public DateOnly Date { get; init; }

    /// <summary>
    /// Gets the reading time in whole seconds attributed to this day.
    /// </summary>
    [JsonPropertyName("readingSeconds")]
    public long ReadingSeconds { get; init; }

    /// <summary>
    /// Gets the number of sessions started on this day.
    /// </summary>
    [JsonPropertyName("sessions")]
    public int Sessions { get; init; }
}

/// <summary>
/// Reading time aggregated for one library item.
/// </summary>
public sealed record BookReadingTimeDto
{
    /// <summary>
    /// Gets the normalized library item identifier.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the total reading time for this item in whole seconds.
    /// </summary>
    [JsonPropertyName("readingSeconds")]
    public long ReadingSeconds { get; init; }

    /// <summary>
    /// Gets the number of sessions recorded for this item.
    /// </summary>
    [JsonPropertyName("sessions")]
    public int Sessions { get; init; }
}

/// <summary>
/// Per-user reading statistics computed from reading sessions and progress.
/// </summary>
public sealed record ReadingStatisticsDto
{
    /// <summary>
    /// Gets the total reading time in whole seconds across all sessions.
    /// </summary>
    [JsonPropertyName("totalReadingSeconds")]
    public long TotalReadingSeconds { get; init; }

    /// <summary>
    /// Gets the total number of recorded sessions (active and closed).
    /// </summary>
    [JsonPropertyName("totalSessions")]
    public int TotalSessions { get; init; }

    /// <summary>
    /// Gets the number of items explicitly marked as finished in progress.
    /// </summary>
    [JsonPropertyName("booksFinished")]
    public int BooksFinished { get; init; }

    /// <summary>
    /// Gets the number of distinct UTC days with positive reading time.
    /// </summary>
    [JsonPropertyName("activeDays")]
    public int ActiveDays { get; init; }

    /// <summary>
    /// Gets the average reading seconds per active day, rounded to two
    /// decimals; 0 when there are no active days.
    /// </summary>
    [JsonPropertyName("dailyAverageSeconds")]
    public double DailyAverageSeconds { get; init; }

    /// <summary>
    /// Gets the current consecutive-day reading streak.
    /// </summary>
    [JsonPropertyName("currentStreakDays")]
    public int CurrentStreakDays { get; init; }

    /// <summary>
    /// Gets the longest consecutive-day reading streak ever recorded.
    /// </summary>
    [JsonPropertyName("longestStreakDays")]
    public int LongestStreakDays { get; init; }

    /// <summary>
    /// Gets the daily breakdown for the last 30 UTC days, oldest first and
    /// ending on the current UTC day, including days with no activity.
    /// </summary>
    [JsonPropertyName("last30Days")]
    public IReadOnlyList<DailyReadingStatisticsDto> Last30Days { get; init; } =
        Array.Empty<DailyReadingStatisticsDto>();

    /// <summary>
    /// Gets the reading time per library item ordered by reading seconds
    /// descending, then item identifier ascending.
    /// </summary>
    [JsonPropertyName("timePerBook")]
    public IReadOnlyList<BookReadingTimeDto> TimePerBook { get; init; } =
        Array.Empty<BookReadingTimeDto>();
}
