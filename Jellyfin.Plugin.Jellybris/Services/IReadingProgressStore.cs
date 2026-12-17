using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Persistent storage contract for per-user reading progress.
/// </summary>
public interface IReadingProgressStore
{
    /// <summary>
    /// Gets the stored reading progress for one user and item.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="itemId">Normalized library item identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The progress record, or null when none has been saved.</returns>
    Task<ReadingProgressRecord?> GetProgressAsync(
        Guid userId,
        string itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every stored reading progress record for one user, newest first,
    /// so clients can synchronize their "Continue reading" shelf across devices.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All stored progress records for the user.</returns>
    Task<IReadOnlyList<ReadingProgressRecord>> ListProgressAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates reading progress, detecting stale <c>lastReadAt</c>
    /// values atomically against the current server record.
    /// </summary>
    /// <param name="progress">Incoming progress record.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Saved record or current record when the write conflicts.</returns>
    Task<ReadingProgressWriteResult> UpsertProgressAsync(
        ReadingProgressRecord progress,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts how many items the user has explicitly marked as finished.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of finished items for that user.</returns>
    Task<int> CountFinishedBooksAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates reading progress for several items in one atomic
    /// transaction, detecting stale <c>lastReadAt</c> values per item. Stale
    /// entries return the current server record without discarding valid
    /// entries in the same batch.
    /// </summary>
    /// <param name="progressList">Incoming progress records (unique user/item pairs).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Results in the same order as <paramref name="progressList"/>.</returns>
    Task<IReadOnlyList<ReadingProgressWriteResult>> UpsertProgressBatchAsync(
        IReadOnlyList<ReadingProgressRecord> progressList,
        CancellationToken cancellationToken = default);
}
