using Jellyfin.Plugin.Jellybris.Configuration;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Reads and persists the live Jellybris plugin configuration. Falls back to
/// defaults when the plugin instance is not available (for example isolated
/// unit tests), so controllers keep working with all modules enabled.
/// </summary>
public sealed class PluginConfigurationStore
{
    private readonly Func<PluginConfiguration?> _accessor;
    private readonly Action<PluginConfiguration> _saver;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfigurationStore"/>
    /// class bound to the live plugin instance.
    /// </summary>
    public PluginConfigurationStore()
        : this(ReadPluginConfiguration, SavePluginConfiguration)
    {
    }

    internal PluginConfigurationStore(
        Func<PluginConfiguration?> accessor,
        Action<PluginConfiguration>? saver = null)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        _accessor = accessor;
        _saver = saver ?? (_ => { });
    }

    /// <summary>
    /// Gets the current configuration or defaults when none can be loaded.
    /// </summary>
    /// <returns>Current plugin configuration.</returns>
    public PluginConfiguration GetConfiguration()
    {
        try
        {
            return _accessor() ?? new PluginConfiguration();
        }
        catch
        {
            return new PluginConfiguration();
        }
    }

    /// <summary>
    /// Persists a validated configuration and returns it.
    /// </summary>
    /// <param name="configuration">Configuration to save.</param>
    /// <returns>The saved configuration.</returns>
    public PluginConfiguration SaveConfiguration(PluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _saver(configuration);
        return configuration;
    }

    private static PluginConfiguration? ReadPluginConfiguration()
    {
        try
        {
            return Plugin.Instance?.Configuration;
        }
        catch
        {
            return null;
        }
    }

    private static void SavePluginConfiguration(PluginConfiguration configuration)
    {
        var plugin = Plugin.Instance
            ?? throw new InvalidOperationException("Jellybris plugin instance is not available.");
        plugin.UpdateConfiguration(configuration);
    }
}
