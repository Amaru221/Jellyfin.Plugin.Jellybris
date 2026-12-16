using Jellyfin.Plugin.Jellybris;
using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class PluginServiceRegistratorTests
{
    [Fact]
    public void RegisterServices_RegistersPluginInfoServiceAsSingleton()
    {
        var services = new ServiceCollection();
        var host = new Mock<IServerApplicationHost>();
        var registrator = new PluginServiceRegistrator();

        registrator.RegisterServices(services, host.Object);

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(PluginInfoService));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);

        using var provider = services.BuildServiceProvider();
        var info = provider.GetRequiredService<PluginInfoService>();
        Assert.Equal("Jellybris", info.Name);
        Assert.Equal(Plugin.PluginId, info.Id);
        Assert.Equal(Plugin.PluginVersion, info.Version);
    }

    [Fact]
    public void RegisterServices_RegistersSqliteAnnotationStoreUnderPluginDataPath()
    {
        var services = new ServiceCollection();
        var dataPath = Path.Combine(Path.GetTempPath(), "jellybris-registration-" + Guid.NewGuid().ToString("N"));
        var paths = new Mock<IApplicationPaths>();
        paths.SetupGet(p => p.DataPath).Returns(dataPath);
        services.AddSingleton(paths.Object);

        new PluginServiceRegistrator().RegisterServices(
            services,
            new Mock<IServerApplicationHost>().Object);

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IAnnotationStore));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        var progressDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IReadingProgressStore));
        Assert.Equal(ServiceLifetime.Singleton, progressDescriptor.Lifetime);
        var blobDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IClientDataBlobStore));
        Assert.Equal(ServiceLifetime.Singleton, blobDescriptor.Lifetime);

        using var provider = services.BuildServiceProvider();
        var store = Assert.IsType<SqliteAnnotationStore>(provider.GetRequiredService<IAnnotationStore>());
        var progressStore = Assert.IsType<SqliteAnnotationStore>(
            provider.GetRequiredService<IReadingProgressStore>());
        var blobStore = Assert.IsType<SqliteAnnotationStore>(
            provider.GetRequiredService<IClientDataBlobStore>());
        Assert.Same(store, progressStore);
        Assert.Same(store, blobStore);
        Assert.Equal(
            Path.Combine(dataPath, "Jellybris", "annotations.db"),
            store.DatabasePath);
    }
}
