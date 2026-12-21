using Jellyfin.Plugin.Jellybris;
using Jellyfin.Plugin.Jellybris.Configuration;
using Jellyfin.Plugin.Jellybris.Services;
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
        var temp = CreateTempDirectory();
        try
        {
            var paths = CreatePaths(temp);
            var serializer = new Mock<IXmlSerializer>();

            var plugin = new Plugin(paths.Object, serializer.Object);

            Assert.Equal("Jellybris", plugin.Name);
            Assert.Equal(Guid.Parse("e3c8cfac-dbf7-450c-a4e4-224c8911a638"), plugin.Id);
            Assert.False(string.IsNullOrWhiteSpace(plugin.Description));
            Assert.Same(plugin, Plugin.Instance);
            Assert.True(File.Exists(new PluginConfigurationSnapshot(Path.Combine(temp, "data", "Jellybris")).FilePath));
        }
        finally
        {
            Plugin.ResetInstanceForTests();
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void PluginConfiguration_InheritsBasePluginConfiguration()
    {
        var configuration = new PluginConfiguration();

        Assert.IsAssignableFrom<MediaBrowser.Model.Plugins.BasePluginConfiguration>(configuration);
    }

    [Fact]
    public void ConfigurationSnapshot_RoundTripsCustomSettingsAndDetectsReset()
    {
        var temp = CreateTempDirectory();
        try
        {
            var snapshot = new PluginConfigurationSnapshot(Path.Combine(temp, "Jellybris"));
            var custom = new PluginConfiguration
            {
                AnnotationsEnabled = false,
                ReadingProgressEnabled = false,
                ClientDataBlobsEnabled = false,
                ReadingSessionsEnabled = false,
                StatisticsEnabled = false,
                FavoritesEnabled = false,
                InactiveSessionTimeoutMinutes = 45,
                MaxAnnotationChangesPerSync = 321,
                MaxProgressBatchSize = 75,
                MaxBlobBatchSize = 60,
                MaxBlobBytes = 4096
            };

            snapshot.Save(custom);
            var loaded = snapshot.TryLoad();

            Assert.NotNull(loaded);
            Assert.False(loaded!.AnnotationsEnabled);
            Assert.False(loaded.ReadingProgressEnabled);
            Assert.False(loaded.ClientDataBlobsEnabled);
            Assert.False(loaded.ReadingSessionsEnabled);
            Assert.False(loaded.StatisticsEnabled);
            Assert.False(loaded.FavoritesEnabled);
            Assert.Equal(45, loaded.InactiveSessionTimeoutMinutes);
            Assert.Equal(321, loaded.MaxAnnotationChangesPerSync);
            Assert.Equal(75, loaded.MaxProgressBatchSize);
            Assert.Equal(60, loaded.MaxBlobBatchSize);
            Assert.Equal(4096, loaded.MaxBlobBytes);

            Assert.True(PluginConfigurationSnapshot.ShouldRestoreSnapshot(new PluginConfiguration(), loaded));
            Assert.False(PluginConfigurationSnapshot.ShouldRestoreSnapshot(custom, loaded));
            Assert.False(PluginConfigurationSnapshot.ShouldRestoreSnapshot(new PluginConfiguration(), new PluginConfiguration()));
            Assert.False(PluginConfigurationSnapshot.ShouldRestoreSnapshot(new PluginConfiguration(), null));
        }
        finally
        {
            Plugin.ResetInstanceForTests();
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void Constructor_RestoresCustomSettingsWhenConfigurationWasReset()
    {
        var temp = CreateTempDirectory();
        try
        {
            var dataRoot = Path.Combine(temp, "data");
            var snapshot = new PluginConfigurationSnapshot(Path.Combine(dataRoot, "Jellybris"));
            snapshot.Save(new PluginConfiguration
            {
                ReadingSessionsEnabled = false,
                MaxBlobBatchSize = 40,
                InactiveSessionTimeoutMinutes = 90
            });

            var plugin = new Plugin(CreatePaths(temp).Object, new Mock<IXmlSerializer>().Object);

            Assert.False(plugin.Configuration.ReadingSessionsEnabled);
            Assert.Equal(40, plugin.Configuration.MaxBlobBatchSize);
            Assert.Equal(90, plugin.Configuration.InactiveSessionTimeoutMinutes);
            var reloaded = snapshot.TryLoad();
            Assert.NotNull(reloaded);
            Assert.Equal(40, reloaded!.MaxBlobBatchSize);
        }
        finally
        {
            Plugin.ResetInstanceForTests();
            Directory.Delete(temp, true);
        }
    }

    [Fact]
    public void UpdateConfiguration_PersistsSnapshotForNextUpgrade()
    {
        var temp = CreateTempDirectory();
        try
        {
            var paths = CreatePaths(temp);
            var plugin = new Plugin(paths.Object, new Mock<IXmlSerializer>().Object);
            var snapshot = new PluginConfigurationSnapshot(Path.Combine(temp, "data", "Jellybris"));

            plugin.UpdateConfiguration(new PluginConfiguration
            {
                AnnotationsEnabled = false,
                ReadingSessionsEnabled = false,
                InactiveSessionTimeoutMinutes = 120,
                MaxBlobBytes = 8192
            });

            var loaded = snapshot.TryLoad();
            Assert.NotNull(loaded);
            Assert.False(loaded!.AnnotationsEnabled);
            Assert.False(loaded.ReadingSessionsEnabled);
            Assert.Equal(120, loaded.InactiveSessionTimeoutMinutes);
            Assert.Equal(8192, loaded.MaxBlobBytes);
        }
        finally
        {
            Plugin.ResetInstanceForTests();
            Directory.Delete(temp, true);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "jellybris-plugin-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static Mock<IApplicationPaths> CreatePaths(string root)
    {
        var dataPath = Path.Combine(root, "data");
        Directory.CreateDirectory(dataPath);
        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(p => p.PluginConfigurationsPath).Returns(root);
        paths.SetupGet(p => p.PluginsPath).Returns(root);
        paths.SetupGet(p => p.DataPath).Returns(dataPath);
        paths.SetupGet(p => p.ProgramDataPath).Returns(root);
        paths.SetupGet(p => p.ConfigurationDirectoryPath).Returns(root);
        paths.SetupGet(p => p.CachePath).Returns(root);
        paths.SetupGet(p => p.TempDirectory).Returns(root);
        return paths;
    }
}
