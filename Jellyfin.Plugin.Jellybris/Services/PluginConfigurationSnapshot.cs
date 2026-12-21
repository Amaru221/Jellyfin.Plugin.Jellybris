using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Configuration;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Mirrors the live plugin configuration in Jellyfin's data directory so
/// administrator preferences survive plugin upgrades even if Jellyfin
/// recreates the plugin XML configuration with defaults.
/// </summary>
public sealed class PluginConfigurationSnapshot
{
    private const int SnapshotFormatVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly object _syncRoot = new();
    private readonly string _filePath;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfigurationSnapshot"/> class.
    /// </summary>
    /// <param name="directoryPath">Directory where the snapshot file is stored.</param>
    public PluginConfigurationSnapshot(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _filePath = Path.Combine(directoryPath, "configuration-snapshot.json");
    }

    /// <summary>
    /// Gets the full path of the configuration snapshot file.
    /// </summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Loads the saved snapshot, or returns <c>null</c> when it does not exist
    /// or cannot be parsed.
    /// </summary>
    /// <returns>Persisted configuration or <c>null</c>.</returns>
    public PluginConfiguration? TryLoad()
    {
        lock (_syncRoot)
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    return null;
                }

                var json = File.ReadAllText(_filePath);
                var envelope = JsonSerializer.Deserialize<SnapshotEnvelope>(json, SerializerOptions);
                return envelope?.Configuration;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Writes the configuration atomically to the snapshot file.
    /// </summary>
    /// <param name="configuration">Configuration to persist.</param>
    public void Save(PluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        lock (_syncRoot)
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var envelope = new SnapshotEnvelope
            {
                Version = SnapshotFormatVersion,
                Configuration = configuration
            };
            var json = JsonSerializer.Serialize(envelope, SerializerOptions);
            var tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, _filePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                        // Best-effort cleanup of the temporary snapshot file.
                    }
                }
            }
        }
    }

    /// <summary>
    /// Returns <c>true</c> when a snapshot should replace a freshly reset
    /// configuration (the live configuration is all defaults while the saved
    /// snapshot contains user customizations).
    /// </summary>
    /// <param name="current">Configuration loaded by Jellyfin.</param>
    /// <param name="snapshot">Previously saved snapshot, if any.</param>
    /// <returns>Whether the snapshot should be restored.</returns>
    internal static bool ShouldRestoreSnapshot(
        PluginConfiguration? current,
        PluginConfiguration? snapshot)
    {
        if (current is null || snapshot is null)
        {
            return false;
        }

        return IsDefaultConfiguration(current) && !IsDefaultConfiguration(snapshot);
    }

    /// <summary>
    /// Returns <c>true</c> when every editable option matches the defaults.
    /// </summary>
    /// <param name="configuration">Configuration to inspect.</param>
    /// <returns>Whether the configuration is entirely default.</returns>
    internal static bool IsDefaultConfiguration(PluginConfiguration configuration)
    {
        var defaults = new PluginConfiguration();
        return configuration.AnnotationsEnabled == defaults.AnnotationsEnabled
            && configuration.ReadingProgressEnabled == defaults.ReadingProgressEnabled
            && configuration.ClientDataBlobsEnabled == defaults.ClientDataBlobsEnabled
            && configuration.ReadingSessionsEnabled == defaults.ReadingSessionsEnabled
            && configuration.StatisticsEnabled == defaults.StatisticsEnabled
            && configuration.FavoritesEnabled == defaults.FavoritesEnabled
            && configuration.InactiveSessionTimeoutMinutes == defaults.InactiveSessionTimeoutMinutes
            && configuration.MaxAnnotationChangesPerSync == defaults.MaxAnnotationChangesPerSync
            && configuration.MaxProgressBatchSize == defaults.MaxProgressBatchSize
            && configuration.MaxBlobBatchSize == defaults.MaxBlobBatchSize
            && configuration.MaxBlobBytes == defaults.MaxBlobBytes;
    }

    private sealed class SnapshotEnvelope
    {
        public int Version { get; set; }

        public PluginConfiguration? Configuration { get; set; }
    }
}
