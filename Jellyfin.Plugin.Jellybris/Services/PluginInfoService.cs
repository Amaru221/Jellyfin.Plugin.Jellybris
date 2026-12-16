using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Exposes Jellybris plugin identity, version and ABI metadata to other services.
/// </summary>
public sealed class PluginInfoService
{
    private static readonly Lazy<XDocument?> PluginXml = new(LoadPluginXml);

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

    /// <summary>
    /// Gets the target Jellyfin ABI version declared in plugin.xml.
    /// </summary>
    public string TargetAbi => ReadPluginXmlValue("TargetAbi", "12.0.0.0");

    /// <summary>
    /// Gets the minimum supported Jellyfin server version declared in plugin.xml.
    /// </summary>
    public string MinServerVersion => ReadPluginXmlValue("MinServerVersion", "12.0.0.0");

    /// <summary>
    /// Gets the maximum supported Jellyfin server version declared in plugin.xml.
    /// </summary>
    public string MaxServerVersion => ReadPluginXmlValue("MaxServerVersion", "12.99.99.99");

    /// <summary>
    /// Gets the tested Jellyfin server version declared in plugin.xml.
    /// </summary>
    public string TestedServerVersion => ReadPluginXmlValue("TestedServerVersion", "12.4.0.0");

    /// <summary>
    /// Gets the .NET runtime description hosting the plugin.
    /// </summary>
    public string RuntimeVersion => RuntimeInformation.FrameworkDescription;

    /// <summary>
    /// Gets the .NET runtime ABI version.
    /// </summary>
    public string RuntimeAbi => RuntimeInformation.FrameworkDescription;

    /// <summary>
    /// Gets a value indicating whether the .NET runtime can load the net10.0 plugin build.
    /// </summary>
    public bool AbiCompatible => Environment.Version.Major >= 10;

    private static string ReadPluginXmlValue(string elementName, string fallback)
    {
        try
        {
            var value = PluginXml.Value?.Root?.Element(elementName)?.Value?.Trim();
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }
        catch
        {
            return fallback;
        }
    }

    private static XDocument? LoadPluginXml()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "plugin.xml");
            return File.Exists(path) ? XDocument.Load(path) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Formats a version string in four-part form when possible.
    /// </summary>
    /// <param name="value">Version string.</param>
    /// <returns>Normalized version string.</returns>
    internal static string NormalizeVersion(string value) =>
        Version.TryParse(value, out var parsed)
            ? parsed.ToString(4)
            : value;
}
