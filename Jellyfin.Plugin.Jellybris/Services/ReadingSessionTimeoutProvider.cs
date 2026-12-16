using Jellyfin.Plugin.Jellybris.Configuration;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Resolves the configured inactivity timeout for reading sessions.
/// </summary>
public sealed class ReadingSessionTimeoutProvider
{
    private readonly Func<PluginConfiguration?> _configurationAccessor;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReadingSessionTimeoutProvider"/>
    /// class that reads the live plugin configuration.
    /// </summary>
    public ReadingSessionTimeoutProvider()
        : this(() => Plugin.Instance?.Configuration)
    {
    }

    internal ReadingSessionTimeoutProvider(Func<PluginConfiguration?> configurationAccessor)
    {
        ArgumentNullException.ThrowIfNull(configurationAccessor);
        _configurationAccessor = configurationAccessor;
    }

    /// <summary>
    /// Gets the effective inactivity timeout from the current plugin
    /// configuration, using the documented default when unavailable.
    /// </summary>
    /// <returns>Positive inactivity timeout.</returns>
    public TimeSpan GetInactiveTimeout()
    {
        var configuration = _configurationAccessor() ?? new PluginConfiguration();
        return configuration.GetInactiveSessionTimeout();
    }
}
