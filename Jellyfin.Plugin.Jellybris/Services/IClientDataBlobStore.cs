using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Persistent storage contract for opaque per-user client data blobs.
/// </summary>
public interface IClientDataBlobStore
{
    /// <summary>
    /// Gets the stored client data blob for one user and item.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="itemId">Normalized library item identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The blob record, or null when none has been saved.</returns>
    Task<ClientDataBlobRecord?> GetBlobAsync(
        Guid userId,
        string itemId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates a client data blob, detecting stale
    /// <c>updatedAt</c> values atomically against the current server record.
    /// </summary>
    /// <param name="blob">Incoming blob record.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Saved record or current record when the write conflicts.</returns>
    Task<ClientDataBlobWriteResult> UpsertBlobAsync(
        ClientDataBlobRecord blob,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates several client data blobs in one atomic transaction,
    /// detecting stale <c>updatedAt</c> values per item. Stale entries return
    /// the current server record without discarding valid entries in the same
    /// batch.
    /// </summary>
    /// <param name="blobs">Incoming blob records (unique user/item pairs).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Results in the same order as <paramref name="blobs"/>.</returns>
    Task<IReadOnlyList<ClientDataBlobWriteResult>> UpsertBlobBatchAsync(
        IReadOnlyList<ClientDataBlobRecord> blobs,
        CancellationToken cancellationToken = default);
}
