namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Exposes Jellybris plugin identity and version to other services.
/// </summary>
public sealed class PluginInfoService
{
    /// <summary>
    /// Gets the plugin display name.
    /// </summary>
    public string Name => Plugin.PluginName;

    /// <summary>
    /// Gets the plugin identifier.
    /// </summary>
    public Guid Id => Plugin.PluginId;

    /// <summary>
    /// Gets the plugin assembly version.
    /// </summary>
    public Version Version => typeof(Plugin).Assembly.GetName().Version ?? Plugin.PluginVersion;
}
