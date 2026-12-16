namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Lifecycle status of a reading session.
/// </summary>
public enum ReadingSessionStatus
{
    /// <summary>
    /// The session is still receiving heartbeats.
    /// </summary>
    Active,

    /// <summary>
    /// The client explicitly ended the session.
    /// </summary>
    Ended,

    /// <summary>
    /// The Jellyfin scheduled task closed the session after inactivity.
    /// </summary>
    TimedOut
}
