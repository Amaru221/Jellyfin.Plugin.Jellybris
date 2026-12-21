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

    [Fact]
    public void RepositoryManifest_DeclaresCurrentAndPreviousVersions()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json")));
        var root = Assert.IsType<JsonElement>(document.RootElement);
        Assert.Equal(JsonValueKind.Array, root.ValueKind);
        var plugin = root.EnumerateArray().Single();
        Assert.Equal(ExpectedGuid, plugin.GetProperty("guid").GetGuid());

        var versions = plugin.GetProperty("versions").EnumerateArray().ToList();
        Assert.True(versions.Count >= 10);
        var names = versions.Select(v => v.GetProperty("version").GetString()!).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        var expectedOrder = names.OrderByDescending(v => Version.Parse(v)).ToList();
        Assert.Equal(expectedOrder, names);
        foreach (var expected in new[]
                 {
                     "0.1.0.0", "0.1.0.1", "0.1.0.2", "0.2.0.0", "0.2.1.0",
                     "0.2.2.0", "0.2.3.0", "0.2.4.0", "0.2.5.0"
                 })
        {
            Assert.Contains(expected, names);
        }

        foreach (var version in versions)
        {
            Assert.StartsWith("https://github.com/Amaru221/Jellyfin.Plugin.Jellybris/releases/download/v", version.GetProperty("sourceUrl").GetString());
            Assert.Matches("^[0-9a-f]{32}$", version.GetProperty("checksum").GetString()!);
            Assert.False(string.IsNullOrWhiteSpace(version.GetProperty("changelog").GetString()));
            Assert.Equal("12.0.0.0", version.GetProperty("targetAbi").GetString());
            Assert.False(string.IsNullOrWhiteSpace(version.GetProperty("timestamp").GetString()));
        }
    }
}
