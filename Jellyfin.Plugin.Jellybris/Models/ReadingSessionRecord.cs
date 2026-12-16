namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Persisted reading session for one user and one library item.
/// </summary>
public sealed record ReadingSessionRecord
{
    /// <summary>
    /// Gets the server-generated session identifier.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    /// Gets the Jellyfin user identifier that owns the session.
    /// </summary>
    public Guid UserId { get; init; }

    /// <summary>
    /// Gets the Jellyfin library item identifier.
    /// </summary>
    public string ItemId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the device identifier that started the session.
    /// </summary>
    public string DeviceId { get; init; } = string.Empty;

    /// <summary>
    /// Gets the server timestamp when the session started in UTC.
    /// </summary>
    public DateTime StartedAt { get; init; }

    /// <summary>
    /// Gets the server timestamp of the last activity (start or heartbeat) in UTC.
    /// </summary>
    public DateTime LastActivityAt { get; init; }

    /// <summary>
    /// Gets the server timestamp when the session was closed in UTC, or null
    /// while active. For timed-out sessions this equals <see cref="LastActivityAt"/>.
    /// </summary>
    public DateTime? EndedAt { get; init; }

    /// <summary>
    /// Gets the closed reading duration in whole seconds; 0 while active.
    /// </summary>
    public long DurationSeconds { get; init; }

    /// <summary>
    /// Gets the lifecycle status.
    /// </summary>
    public ReadingSessionStatus Status { get; init; }
}

/// <summary>
/// Outcome of a heartbeat or end operation on a reading session.
/// </summary>
public enum ReadingSessionUpdateOutcome
{
    /// <summary>
    /// The active session was updated.
    /// </summary>
    Updated,

    /// <summary>
    /// The session was already closed and was returned unchanged.
    /// </summary>
    AlreadyClosed,

    /// <summary>
    /// No session exists for that user and identifier.
    /// </summary>
    NotFound
}

/// <summary>
/// Result of a heartbeat or end operation on a reading session.
/// </summary>
/// <param name="Record">Current session record, or null when not found.</param>
/// <param name="Outcome">Operation outcome.</param>
public sealed record ReadingSessionUpdateResult(
    ReadingSessionRecord? Record,
    ReadingSessionUpdateOutcome Outcome);
