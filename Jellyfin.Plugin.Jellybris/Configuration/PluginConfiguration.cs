using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Jellybris.Configuration;

/// <summary>
/// Jellybris plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Default inactivity timeout in minutes used to auto-close reading sessions.
    /// </summary>
    public const int DefaultInactiveSessionTimeoutMinutes = 30;

    /// <summary>
    /// Minimum configurable inactivity timeout in minutes.
    /// </summary>
    public const int MinInactiveSessionTimeoutMinutes = 1;

    /// <summary>
    /// Maximum configurable inactivity timeout in minutes (7 days).
    /// </summary>
    public const int MaxInactiveSessionTimeoutMinutes = 10_080;

    /// <summary>
    /// Gets or sets the inactivity timeout in minutes after which the scheduled
    /// task closes active reading sessions. Defaults to 30 minutes.
    /// </summary>
    public int InactiveSessionTimeoutMinutes { get; set; } = DefaultInactiveSessionTimeoutMinutes;

    /// <summary>
    /// Gets the effective inactivity timeout, falling back to the default for
    /// non-positive values and clamping to the documented range.
    /// </summary>
    /// <returns>Positive inactivity timeout.</returns>
    public TimeSpan GetInactiveSessionTimeout()
    {
        var minutes = InactiveSessionTimeoutMinutes <= 0
            ? DefaultInactiveSessionTimeoutMinutes
            : InactiveSessionTimeoutMinutes;
        minutes = Math.Clamp(minutes, MinInactiveSessionTimeoutMinutes, MaxInactiveSessionTimeoutMinutes);
        return TimeSpan.FromMinutes(minutes);
    }
}
