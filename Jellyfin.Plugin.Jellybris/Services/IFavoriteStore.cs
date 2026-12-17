using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Persistent storage contract for per-user favorite synchronization.
/// </summary>
public interface IFavoriteStore
{
    /// <summary>
    /// Gets the stored favorite state for one user and item.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="itemId">Normalized library item identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The favorite record, or null when none has been saved.</returns>
    Task<FavoriteRecord?> GetFavoriteAsync(
        Guid userId,
        string itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every stored favorite record for one user, including unfavorited
    /// tombstones so deletions propagate to other devices.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Favorite records ordered by client update timestamp.</returns>
    Task<IReadOnlyList<FavoriteRecord>> ListFavoritesAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates a favorite state, detecting stale client timestamps
    /// atomically against the current server record.
    /// </summary>
    /// <param name="favorite">Incoming favorite record.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Saved record or current record when the write conflicts.</returns>
    Task<FavoriteWriteResult> UpsertFavoriteAsync(
        FavoriteRecord favorite,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates favorite state for several items in one atomic
    /// transaction, detecting stale client timestamps per item.
    /// </summary>
    /// <param name="favorites">Incoming favorite records (unique user/item pairs).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Results in the same order as <paramref name="favorites"/>.</returns>
    Task<IReadOnlyList<FavoriteWriteResult>> UpsertFavoriteBatchAsync(
        IReadOnlyList<FavoriteRecord> favorites,
        CancellationToken cancellationToken = default);
}
