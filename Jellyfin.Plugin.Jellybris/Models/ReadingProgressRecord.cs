namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Persisted reading progress for one user and one library item, covering the
/// three synchronization tiers (universal, page and chapter).
/// </summary>
public sealed record ReadingProgressRecord
{
    /// <summary>
    /// Gets the Jellyfin user identifier that owns the progress.
    /// </summary>
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the Jellyfin library item identifier (book/comic/audiobook).
    /// </summary>
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the reading percentage from 0 to 100.
    /// </summary>
    public double Percentage { get; init; }

    /// <summary>
    /// Gets the opaque position token (CFI/offset/etc.).
    /// </summary>
    public string Position { get; init; } = string.Empty;

    /// <summary>
    /// Gets whether the book was marked as finished.
    /// </summary>
    public bool IsFinished { get; init; }

    /// <summary>
    /// Gets the current page (Tier 2).
    /// </summary>
    public int CurrentPage { get; init; }

    /// <summary>
    /// Gets the total pages (Tier 2).
    /// </summary>
    public int TotalPages { get; init; }

    /// <summary>
    /// Gets the zero-based chapter index (Tier 3).
    /// </summary>
    public int ChapterIndex { get; init; }

    /// <summary>
    /// Gets the chapter title (Tier 3).
    /// </summary>
    public string ChapterTitle { get; init; } = string.Empty;

    /// <summary>
    /// Gets the page within the current chapter (Tier 3).
    /// </summary>
    public int PageInChapter { get; init; }

    /// <summary>
    /// Gets the total pages within the current chapter (Tier 3).
    /// </summary>
    public int TotalPagesInChapter { get; init; }

    /// <summary>
    /// Gets the device identifier of the last writer.
    /// </summary>
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the client timestamp of the last read event in UTC.
    /// </summary>
    public DateTime LastReadAt { get; init; }

    /// <summary>
    /// Gets the last server update timestamp in UTC.
    /// </summary>
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the monotonic server revision.
    /// </summary>
    public int Revision { get; init; }
}

/// <summary>
/// Result of attempting to persist reading progress, including the current
/// server record when a stale <c>lastReadAt</c> triggers a conflict.
/// </summary>
/// <param name="Record">Saved record, or the current server record on conflict.</param>
/// <param name="Conflict">True when the write was rejected due to a stale <c>lastReadAt</c>.</param>
public sealed record ReadingProgressWriteResult(ReadingProgressRecord Record, bool Conflict);
