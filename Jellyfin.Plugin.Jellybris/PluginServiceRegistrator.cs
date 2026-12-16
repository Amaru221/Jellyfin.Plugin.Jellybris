using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Jellybris;

/// <summary>
/// Registers Jellybris plugin services in Jellyfin's dependency injection container.
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        ArgumentNullException.ThrowIfNull(serviceCollection);

        serviceCollection.AddSingleton<PluginInfoService>();
        serviceCollection.AddSingleton(provider =>
        {
            var paths = provider.GetRequiredService<IApplicationPaths>();
            var databasePath = SqliteAnnotationStore.GetDefaultDatabasePath(paths.DataPath);
            return new SqliteAnnotationStore(databasePath);
        });
        serviceCollection.AddSingleton<IAnnotationStore>(provider =>
            provider.GetRequiredService<SqliteAnnotationStore>());
        serviceCollection.AddSingleton<IReadingProgressStore>(provider =>
            provider.GetRequiredService<SqliteAnnotationStore>());
        serviceCollection.AddSingleton<IClientDataBlobStore>(provider =>
            provider.GetRequiredService<SqliteAnnotationStore>());
    }
}
