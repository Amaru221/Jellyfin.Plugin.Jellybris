using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Persistent storage contract for reading sessions.
/// </summary>
public interface IReadingSessionStore
{
    /// <summary>
    /// Starts a new active reading session for one user and item using the
    /// server clock.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="itemId">Normalized library item identifier.</param>
    /// <param name="deviceId">Device identifier (may be empty).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created active session.</returns>
    Task<ReadingSessionRecord> StartSessionAsync(
        Guid userId,
        string itemId,
        string deviceId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets one session owned by the user.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The session record, or null when not found for that user.</returns>
    Task<ReadingSessionRecord?> GetSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a heartbeat for an active session, updating its last activity
    /// timestamp to the server clock.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated session, already-closed session, or not-found outcome.</returns>
    Task<ReadingSessionUpdateResult> HeartbeatSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends an active session using the server clock. Ending an already closed
    /// session is idempotent and returns the existing session.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated session, already-closed session, or not-found outcome.</returns>
    Task<ReadingSessionUpdateResult> EndSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes all active sessions whose last activity is at least
    /// <paramref name="inactivityTimeout"/> old, marking them as timed out and
    /// computing their duration up to the last activity timestamp.
    /// </summary>
    /// <param name="inactivityTimeout">Positive inactivity timeout.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of sessions closed.</returns>
    Task<int> CloseInactiveSessionsAsync(
        TimeSpan inactivityTimeout,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every reading session owned by the user, ordered by start time
    /// and session identifier.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>All sessions (active and closed) for that user.</returns>
    Task<IReadOnlyList<ReadingSessionRecord>> ListSessionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
