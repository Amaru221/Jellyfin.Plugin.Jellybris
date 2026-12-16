namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Persisted opaque JSON client data blob for one user and one library item.
/// <see cref="Data"/> is stored verbatim without semantic interpretation.
/// </summary>
public sealed record ClientDataBlobRecord
{
    /// <summary>
    /// Gets the Jellyfin user identifier that owns the blob.
    /// </summary>
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the Jellyfin library item identifier.
    /// </summary>
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the opaque JSON payload stored as literal text.
    /// </summary>
    public string Data { get; init; } = string.Empty;

    /// <summary>
    /// Gets the device identifier of the last writer.
    /// </summary>
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the client modification timestamp used as the conflict vector,
    /// or the server time when the client omitted it.
    /// </summary>
    public DateTime UpdatedAt { get; init; }

    /// <summary>
    /// Gets the last server write timestamp in UTC.
    /// </summary>
    public DateTime ServerUpdatedAt { get; init; }

    /// <summary>
    /// Gets the monotonic server revision.
    /// </summary>
    public int Revision { get; init; }
}

/// <summary>
/// Result of attempting to persist a client data blob. On conflict,
/// <see cref="Record"/> contains the current server blob.
/// </summary>
/// <param name="Record">Saved record, or current server record on conflict.</param>
/// <param name="Conflict">True when the incoming <c>updatedAt</c> was stale.</param>
public sealed record ClientDataBlobWriteResult(ClientDataBlobRecord Record, bool Conflict);
