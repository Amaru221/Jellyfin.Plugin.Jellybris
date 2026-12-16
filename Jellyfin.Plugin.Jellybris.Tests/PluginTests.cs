using Jellyfin.Plugin.Jellybris;
using Jellyfin.Plugin.Jellybris.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Model.Serialization;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class PluginTests
{
    [Fact]
    public void Constructor_SetsIdentityAndSingleton()
    {
        var temp = Path.GetTempPath();
        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(p => p.PluginConfigurationsPath).Returns(temp);
        paths.SetupGet(p => p.PluginsPath).Returns(temp);
        paths.SetupGet(p => p.DataPath).Returns(temp);
        paths.SetupGet(p => p.ProgramDataPath).Returns(temp);
        paths.SetupGet(p => p.ConfigurationDirectoryPath).Returns(temp);
        paths.SetupGet(p => p.CachePath).Returns(temp);
        paths.SetupGet(p => p.TempDirectory).Returns(temp);
        var serializer = new Mock<IXmlSerializer>();

        var plugin = new Plugin(paths.Object, serializer.Object);

        Assert.Equal("Jellybris", plugin.Name);
        Assert.Equal(Guid.Parse("e3c8cfac-dbf7-450c-a4e4-224c8911a638"), plugin.Id);
        Assert.False(string.IsNullOrWhiteSpace(plugin.Description));
        Assert.Same(plugin, Plugin.Instance);
    }

    [Fact]
    public void PluginConfiguration_InheritsBasePluginConfiguration()
    {
        var configuration = new PluginConfiguration();

        Assert.IsAssignableFrom<MediaBrowser.Model.Plugins.BasePluginConfiguration>(configuration);
    }
}
