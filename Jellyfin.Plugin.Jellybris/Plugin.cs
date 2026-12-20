using Jellyfin.Plugin.Jellybris.Configuration;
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
    public static readonly Version PluginVersion = new(0, 2, 5, 0);

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <param name="xmlSerializer">Jellyfin XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>
    /// Gets the current plugin instance.
    /// </summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => PluginName;

    /// <inheritdoc />
    public override Guid Id => PluginId;

    /// <inheritdoc />
    public override string Description =>
        "Sincroniza entre dispositivos las anotaciones, el progreso de lectura, los datos del cliente y las sesiones de lectura de Jellybris mediante Jellyfin.";

    /// <summary>
    /// Embedded dashboard configuration/diagnostics page name.
    /// </summary>
    public const string ConfigurationPageResource =
        "Jellyfin.Plugin.Jellybris.Configuration.configPage.html";

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = PluginName,
                DisplayName = PluginName,
                EmbeddedResourcePath = ConfigurationPageResource
            }
        };
    }
}
