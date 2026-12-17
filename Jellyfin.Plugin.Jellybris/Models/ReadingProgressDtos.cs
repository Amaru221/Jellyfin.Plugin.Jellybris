using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Client payload to create or update the authenticated user's reading progress
/// for one library item. The route item identifier identifies the book; the
/// user identifier always comes from the authenticated Jellyfin identity.
/// </summary>
public record ReadingProgressUpdateRequest
{
    /// <summary>
    /// Gets the reading percentage from 0 to 100 (Tier 1, universal).
    /// </summary>
    [JsonPropertyName("percentage")]
    public double Percentage { get; init; }

    /// <summary>
    /// Gets the opaque position token such as an EPUB CFI or byte offset (Tier 1).
    /// </summary>
    [JsonPropertyName("position")]
    public string? Position { get; init; }

    /// <summary>
    /// Gets whether the book was explicitly marked as finished (Tier 1).
    /// </summary>
    [JsonPropertyName("isFinished")]
    public bool IsFinished { get; init; }

    /// <summary>
    /// Gets the current page (Tier 2, page-based formats such as PDF/CBZ).
    /// </summary>
    [JsonPropertyName("currentPage")]
    public int CurrentPage { get; init; }

    /// <summary>
    /// Gets the total page count (Tier 2).
    /// </summary>
    [JsonPropertyName("totalPages")]
    public int TotalPages { get; init; }

    /// <summary>
    /// Gets the zero-based chapter index (Tier 3, chapter-based formats such as EPUB/FB2).
    /// </summary>
    [JsonPropertyName("chapterIndex")]
    public int ChapterIndex { get; init; }

    /// <summary>
    /// Gets the chapter title (Tier 3).
    /// </summary>
    [JsonPropertyName("chapterTitle")]
    public string? ChapterTitle { get; init; }

    /// <summary>
    /// Gets the page within the current chapter (Tier 3).
    /// </summary>
    [JsonPropertyName("pageInChapter")]
    public int PageInChapter { get; init; }

    /// <summary>
    /// Gets the total pages within the current chapter (Tier 3).
    /// </summary>
    [JsonPropertyName("totalPagesInChapter")]
    public int TotalPagesInChapter { get; init; }

    /// <summary>
    /// Gets the optional identifier of the device that produced this progress update.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; init; }

    /// <summary>
    /// Gets the client timestamp of the last read event. When an existing server
    /// record has a newer <c>lastReadAt</c>, the server returns <c>409 Conflict</c>
    /// with its current state so the client can merge without losing progress.
    /// </summary>
    [JsonPropertyName("lastReadAt")]
    public DateTime? LastReadAt { get; init; }
}

/// <summary>
/// One reading progress update inside a batch. It carries the same payload as
/// the single-item request plus the target library item identifier.
/// </summary>
public sealed record ReadingProgressBatchEntry : ReadingProgressUpdateRequest
{
    /// <summary>
    /// Gets the Jellyfin library item identifier (GUID) to update.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;
}

/// <summary>
/// Request payload to update reading progress for up to 100 library items in a
/// single offline-first reconciliation call.
/// </summary>
public sealed record ReadingProgressBatchRequest
{
    /// <summary>
    /// Gets the progress changes to apply. Item identifiers must be valid,
    /// non-empty, unique GUIDs within the batch.
    /// </summary>
    [JsonPropertyName("changes")]
    public IReadOnlyList<ReadingProgressBatchEntry> Changes { get; init; } =
        Array.Empty<ReadingProgressBatchEntry>();
}

/// <summary>
/// Per-item outcome of a batch progress update.
/// </summary>
public sealed record ReadingProgressBatchResult
{
    /// <summary>
    /// Gets the normalized library item identifier.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets whether the incoming change was rejected as stale. When true,
    /// <see cref="Progress"/> contains the current server state.
    /// </summary>
    [JsonPropertyName("conflict")]
    public bool Conflict { get; init; }

    /// <summary>
    /// Gets the saved progress, or the current server progress on conflict.
    /// </summary>
    [JsonPropertyName("progress")]
    public ReadingProgressDto Progress { get; init; } = new();
}

/// <summary>
/// Batch progress update response. Conflicts are reported per item without
/// discarding the valid changes in the same batch.
/// </summary>
public sealed record ReadingProgressBatchResponse
{
    /// <summary>
    /// Gets the number of non-conflicting changes saved by the server.
    /// </summary>
    [JsonPropertyName("applied")]
    public int Applied { get; init; }

    /// <summary>
    /// Gets the number of changes rejected as stale conflicts.
    /// </summary>
    [JsonPropertyName("conflicts")]
    public int Conflicts { get; init; }

    /// <summary>
    /// Gets the per-item outcomes in the same order as the request changes.
    /// </summary>
    [JsonPropertyName("results")]
    public IReadOnlyList<ReadingProgressBatchResult> Results { get; init; } =
        Array.Empty<ReadingProgressBatchResult>();
}

/// <summary>
/// Full list of reading progress records for the authenticated user, used to
/// synchronize the "Continue reading" shelf across devices.
/// </summary>
public sealed record ReadingProgressListResponse
{
    /// <summary>
    /// Gets the stored progress records ordered by last read time (newest first).
    /// </summary>
    [JsonPropertyName("items")]
    public IReadOnlyList<ReadingProgressDto> Items { get; init; } =
        Array.Empty<ReadingProgressDto>();
}

/// <summary>
/// Reading progress representation returned by the plugin API.
/// </summary>
public sealed record ReadingProgressDto
{
    /// <summary>
    /// Gets the owner user identifier.
    /// </summary>
    [JsonPropertyName("userId")]
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the library item identifier.
    /// </summary>
    [JsonPropertyName("itemId")]
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the reading percentage from 0 to 100.
    /// </summary>
    [JsonPropertyName("percentage")]
    public double Percentage { get; init; }

    /// <summary>
    /// Gets the opaque position token (CFI/offset).
    /// </summary>
    [JsonPropertyName("position")]
    public string Position { get; init; } = string.Empty;

    /// <summary>
    /// Gets whether the book is marked as finished.
    /// </summary>
    [JsonPropertyName("isFinished")]
    public bool IsFinished { get; init; }

    /// <summary>
    /// Gets the current page.
    /// </summary>
    [JsonPropertyName("currentPage")]
    public int CurrentPage { get; init; }

    /// <summary>
    /// Gets the total page count.
    /// </summary>
    [JsonPropertyName("totalPages")]
    public int TotalPages { get; init; }

    /// <summary>
    /// Gets the zero-based chapter index.
    /// </summary>
    [JsonPropertyName("chapterIndex")]
    public int ChapterIndex { get; init; }

    /// <summary>
    /// Gets the chapter title.
    /// </summary>
    [JsonPropertyName("chapterTitle")]
    public string ChapterTitle { get; init; } = string.Empty;

    /// <summary>
    /// Gets the page within the current chapter.
    /// </summary>
    [JsonPropertyName("pageInChapter")]
    public int PageInChapter { get; init; }

    /// <summary>
    /// Gets the total pages within the current chapter.
    /// </summary>
    [JsonPropertyName("totalPagesInChapter")]
    public int TotalPagesInChapter { get; init; }

    /// <summary>
    /// Gets the device identifier associated with the last update.
    /// </summary>
    [JsonPropertyName("deviceId")]
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the client timestamp of the last read event in UTC.
    /// </summary>
    [JsonPropertyName("lastReadAt")]
    public DateTime LastReadAt { get; init; }

    /// <summary>
    /// Gets the last server update timestamp in UTC.
    /// </summary>
    [JsonPropertyName("updatedAt")]
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the monotonic server revision.
    /// </summary>
    [JsonPropertyName("revision")]
    public int Revision { get; init; }

    /// <summary>
    /// Maps a stored record to its API representation.
    /// </summary>
    /// <param name="record">Stored reading progress record.</param>
    /// <returns>API DTO.</returns>
    public static ReadingProgressDto FromRecord(ReadingProgressRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new ReadingProgressDto
        {
            UserId = record.UserId,
            ItemId = record.ItemId,
            Percentage = record.Percentage,
            Position = record.Position,
            IsFinished = record.IsFinished,
            CurrentPage = record.CurrentPage,
            TotalPages = record.TotalPages,
            ChapterIndex = record.ChapterIndex,
            ChapterTitle = record.ChapterTitle,
            PageInChapter = record.PageInChapter,
            TotalPagesInChapter = record.TotalPagesInChapter,
            DeviceId = record.DeviceId,
            LastReadAt = record.LastReadAt,
            UpdatedAt = record.UpdatedAt,
            Revision = record.Revision
        };
    }
}
