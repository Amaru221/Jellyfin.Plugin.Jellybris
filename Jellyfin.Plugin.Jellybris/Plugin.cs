using Jellyfin.Plugin.Jellybris.Configuration;
using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.Jellybris;

/// <summary>
/// Main plugin entry point for Jellybris annotation synchronization.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>
    /// Stable plugin display name.
    /// </summary>
    public const string PluginName = "Jellybris";

    /// <summary>
    /// Stable plugin identifier shared with plugin.xml and meta.json.
    /// </summary>
    public static readonly Guid PluginId = Guid.Parse("e3c8cfac-dbf7-450c-a4e4-224c8911a638");

    /// <summary>
    /// Plugin semantic version (four-part Jellyfin format).
    /// </summary>
    public static readonly Version PluginVersion = new(0, 2, 8, 0);

    private readonly PluginConfigurationSnapshot _configurationSnapshot;

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <param name="xmlSerializer">Jellyfin XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        _configurationSnapshot = new PluginConfigurationSnapshot(
            Path.Combine(applicationPaths.DataPath, "Jellybris"));
        RestoreOrCreateConfigurationSnapshot();
    }

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <summary>
    /// Clears the singleton between isolated unit tests.
    /// </summary>
    internal static void ResetInstanceForTests() => Instance = null;

    /// <inheritdoc />
    public override string Name => PluginName;

    /// <inheritdoc />
    public override Guid Id => PluginId;

    /// <inheritdoc />
    public override string Description =>
        "Sincroniza entre dispositivos las anotaciones, el progreso de lectura, los datos del cliente y las sesiones de lectura de Jellybris mediante Jellyfin.";

    /// <summary>
    /// Persists administrator settings in Jellyfin's plugin XML and in a
    /// version-independent snapshot so they survive plugin updates.
    /// </summary>
    /// <param name="configuration">Validated configuration to persist.</param>
    public override void SaveConfiguration(PluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        base.SaveConfiguration(configuration);
        try
        {
            _configurationSnapshot.Save(configuration);
        }
        catch
        {
            // The live XML configuration is already saved; snapshot mirroring
            // is best-effort and must never break the admin UI.
        }
    }

    /// <summary>
    /// Embedded dashboard configuration/diagnostics page name.
    /// </summary>
    public const string ConfigurationPageResource =
        "Jellyfin.Plugin.Jellybris.Configuration.configPage.html";

    /// <summary>
    /// Embedded standalone admin UI document loaded inside the dashboard iframe.
    /// </summary>
    public const string AdminUiResource =
        "Jellyfin.Plugin.Jellybris.Configuration.configUi.html";

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = "JellybrisAdmin",
                DisplayName = PluginName,
                EmbeddedResourcePath = ConfigurationPageResource
            }
        };
    }

    private void RestoreOrCreateConfigurationSnapshot()
    {
        try
        {
            var current = Configuration ?? new PluginConfiguration();
            var snapshot = _configurationSnapshot.TryLoad();
            if (PluginConfigurationSnapshot.ShouldRestoreSnapshot(current, snapshot))
            {
                UpdateConfiguration(snapshot!);
                _configurationSnapshot.Save(snapshot!);
                return;
            }

            _configurationSnapshot.Save(current);
        }
        catch
        {
            // Never prevent the plugin from loading because the mirror could
            // not be read or written.
        }
    }
}
