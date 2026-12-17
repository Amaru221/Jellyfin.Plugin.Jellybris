namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Persisted favorite flag for one user and one library item. Unfavoriting is
/// stored as a record with <see cref="IsFavorite"/> set to false so the change
/// can be synchronized as a tombstone to other devices.
/// </summary>
public sealed record FavoriteRecord
{
    /// <summary>
    /// Gets the Jellyfin user identifier that owns the favorite state.
    /// </summary>
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the Jellyfin library item identifier (book/comic/audiobook).
    /// </summary>
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets whether the item is currently marked as favorite.
    /// </summary>
    public bool IsFavorite { get; init; }

    /// <summary>
    /// Gets the identifier of the device that produced the last change.
    /// </summary>
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the client timestamp of the last favorite change in UTC. Used as
    /// the conflict vector for last-write-wins reconciliation.
    /// </summary>
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the last server update timestamp in UTC.
    /// </summary>
    public DateTime ServerUpdatedAt { get; init; }

    /// <summary>
    /// Gets the monotonic server revision.
    /// </summary>
    public int Revision { get; init; }
}

/// <summary>
/// Result of attempting to persist a favorite change, including the current
/// server record when a stale <see cref="FavoriteRecord.UpdatedAt"/> triggers
/// a conflict.
/// </summary>
/// <param name="Record">Saved record, or the current server record on conflict.</param>
/// <param name="Conflict">True when the write was rejected as stale.</param>
public sealed record FavoriteWriteResult(FavoriteRecord Record, bool Conflict);
