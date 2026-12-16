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
    /// Creates or updates reading progress, detecting stale <c>lastReadAt</c>
    /// values atomically against the current server record.
    /// </summary>
    /// <param name="progress">Incoming progress record.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Saved record or current record when the write conflicts.</returns>
    Task<ReadingProgressWriteResult> UpsertProgressAsync(
        ReadingProgressRecord progress,
        CancellationToken cancellationToken = default);
}
