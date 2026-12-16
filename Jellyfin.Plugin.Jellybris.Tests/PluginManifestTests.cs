using System.Text.Json;
using System.Xml.Linq;
using Jellyfin.Plugin.Jellybris;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class PluginManifestTests
{
    private static readonly Guid ExpectedGuid = Guid.Parse("e3c8cfac-dbf7-450c-a4e4-224c8911a638");

    [Fact]
    public void PluginXml_MatchesPluginIdentityAndJellyfin12Range()
    {
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "plugin.xml"));
        var root = Assert.IsType<XElement>(document.Root);

        Assert.Equal("Jellybris", root.Element("Name")?.Value);
        Assert.Equal(ExpectedGuid, Guid.Parse(root.Element("Guid")!.Value));
        Assert.Equal(Plugin.PluginVersion, Version.Parse(root.Element("Version")!.Value));
        Assert.Equal(Version.Parse("12.0.0.0"), Version.Parse(root.Element("TargetAbi")!.Value));
        Assert.Equal(Version.Parse("12.0.0.0"), Version.Parse(root.Element("MinServerVersion")!.Value));
        Assert.Equal(Version.Parse("12.99.99.99"), Version.Parse(root.Element("MaxServerVersion")!.Value));
        Assert.Equal(Version.Parse("12.4.0.0"), Version.Parse(root.Element("TestedServerVersion")!.Value));
        Assert.Equal("Amaru221", root.Element("Owner")?.Value);
    }

    [Fact]
    public void MetaJson_MatchesPluginIdentityAndAssembly()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "meta.json")));
        var root = document.RootElement;

        Assert.Equal(ExpectedGuid, root.GetProperty("guid").GetGuid());
        Assert.Equal("Jellybris", root.GetProperty("name").GetString());
        Assert.Equal(Plugin.PluginVersion, Version.Parse(root.GetProperty("version").GetString()!));
        Assert.Equal(Version.Parse("12.0.0.0"), Version.Parse(root.GetProperty("targetAbi").GetString()!));
        Assert.Equal("Active", root.GetProperty("status").GetString());

        var assemblies = root.GetProperty("assemblies").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Equal(
            new[]
            {
                "Jellyfin.Plugin.Jellybris.dll",
                "Microsoft.Data.Sqlite.dll",
                "SQLitePCLRaw.batteries_v2.dll",
                "SQLitePCLRaw.core.dll",
                "SQLitePCLRaw.provider.e_sqlite3.dll"
            },
            assemblies);
    }

    [Fact]
    public void AssemblyVersion_MatchesManifestVersion()
    {
        Assert.Equal(Plugin.PluginVersion, typeof(Plugin).Assembly.GetName().Version);
    }
}
