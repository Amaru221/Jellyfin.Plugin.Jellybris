using Jellyfin.Plugin.Jellybris;
using Jellyfin.Plugin.Jellybris.Services;
using Jellyfin.Plugin.Jellybris.Tasks;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Model.Tasks;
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
        services.AddLogging();

        new PluginServiceRegistrator().RegisterServices(
            services,
            new Mock<IServerApplicationHost>().Object);

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IAnnotationStore));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        var progressDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IReadingProgressStore));
        Assert.Equal(ServiceLifetime.Singleton, progressDescriptor.Lifetime);
        var blobDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IClientDataBlobStore));
        Assert.Equal(ServiceLifetime.Singleton, blobDescriptor.Lifetime);
        var adminDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IAdminStore));
        Assert.Equal(ServiceLifetime.Singleton, adminDescriptor.Lifetime);
        var syncStateDescriptor = Assert.Single(services, d => d.ServiceType == typeof(ISyncStateStore));
        Assert.Equal(ServiceLifetime.Singleton, syncStateDescriptor.Lifetime);
        var configurationDescriptor = Assert.Single(
            services,
            d => d.ServiceType == typeof(PluginConfigurationStore));
        Assert.Equal(ServiceLifetime.Singleton, configurationDescriptor.Lifetime);
        var sessionDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IReadingSessionStore));
        Assert.Equal(ServiceLifetime.Singleton, sessionDescriptor.Lifetime);
        var timeoutDescriptor = Assert.Single(
            services,
            d => d.ServiceType == typeof(ReadingSessionTimeoutProvider));
        Assert.Equal(ServiceLifetime.Singleton, timeoutDescriptor.Lifetime);
        var statisticsDescriptor = Assert.Single(
            services,
            d => d.ServiceType == typeof(ReadingStatisticsService));
        Assert.Equal(ServiceLifetime.Singleton, statisticsDescriptor.Lifetime);
        var scheduledTaskDescriptor = Assert.Single(services, d => d.ServiceType == typeof(IScheduledTask));
        Assert.Equal(ServiceLifetime.Singleton, scheduledTaskDescriptor.Lifetime);

        using var provider = services.BuildServiceProvider();
        var store = Assert.IsType<SqliteAnnotationStore>(provider.GetRequiredService<IAnnotationStore>());
        var progressStore = Assert.IsType<SqliteAnnotationStore>(
            provider.GetRequiredService<IReadingProgressStore>());
        var blobStore = Assert.IsType<SqliteAnnotationStore>(
            provider.GetRequiredService<IClientDataBlobStore>());
        var adminStore = Assert.IsType<SqliteAnnotationStore>(
            provider.GetRequiredService<IAdminStore>());
        var syncStateStore = Assert.IsType<SqliteAnnotationStore>(
            provider.GetRequiredService<ISyncStateStore>());
        var sessionStore = Assert.IsType<SqliteAnnotationStore>(
            provider.GetRequiredService<IReadingSessionStore>());
        Assert.Same(store, progressStore);
        Assert.Same(store, blobStore);
        Assert.Same(store, adminStore);
        Assert.Same(store, syncStateStore);
        Assert.Same(store, sessionStore);
        var task = Assert.IsType<CloseInactiveReadingSessionsTask>(
            provider.GetRequiredService<IScheduledTask>());
        Assert.Same(task, provider.GetRequiredService<CloseInactiveReadingSessionsTask>());
        Assert.NotNull(provider.GetRequiredService<ReadingSessionTimeoutProvider>());
        Assert.NotNull(provider.GetRequiredService<ReadingStatisticsService>());
        Assert.Equal(
            Path.Combine(dataPath, "Jellybris", "annotations.db"),
            store.DatabasePath);
    }
}
