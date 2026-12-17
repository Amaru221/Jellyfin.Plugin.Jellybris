using Jellyfin.Plugin.Jellybris.Validation;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Jellybris.Configuration;

/// <summary>
/// Jellybris plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Default inactivity timeout in minutes used to auto-close reading sessions.
    /// </summary>
    public const int DefaultInactiveSessionTimeoutMinutes = 30;

    /// <summary>
    /// Minimum configurable inactivity timeout in minutes.
    /// </summary>
    public const int MinInactiveSessionTimeoutMinutes = 1;

    /// <summary>
    /// Maximum configurable inactivity timeout in minutes (7 days).
    /// </summary>
    public const int MaxInactiveSessionTimeoutMinutes = 10_080;

    /// <summary>
    /// Minimum configurable batch size for progress/blob batches and sync changes.
    /// </summary>
    public const int MinConfiguredBatchSize = 1;

    /// <summary>
    /// Maximum configurable batch size for progress/blob batches and sync changes.
    /// </summary>
    public const int MaxConfiguredBatchSize = 500;

    /// <summary>
    /// Minimum configurable blob JSON size in UTF-8 bytes.
    /// </summary>
    public const int MinConfiguredBlobBytes = 1024;

    /// <summary>
    /// Maximum configurable blob JSON size in UTF-8 bytes.
    /// </summary>
    public const int MaxConfiguredBlobBytes = 1_048_576;

    /// <summary>
    /// Gets or sets a value indicating whether annotation endpoints are enabled.
    /// </summary>
    public bool AnnotationsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether reading progress endpoints are enabled.
    /// </summary>
    public bool ReadingProgressEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether client data blob endpoints are enabled.
    /// </summary>
    public bool ClientDataBlobsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether reading session endpoints are enabled.
    /// </summary>
    public bool ReadingSessionsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether statistics endpoints are enabled.
    /// </summary>
    public bool StatisticsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether favorites endpoints are enabled.
    /// </summary>
    public bool FavoritesEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the inactivity timeout in minutes after which the scheduled
    /// task closes active reading sessions. Defaults to 30 minutes.
    /// </summary>
    public int InactiveSessionTimeoutMinutes { get; set; } = DefaultInactiveSessionTimeoutMinutes;

    /// <summary>
    /// Gets or sets the maximum number of annotation changes accepted in one
    /// incremental sync request.
    /// </summary>
    public int MaxAnnotationChangesPerSync { get; set; } = AnnotationValidator.MaxChangesPerSync;

    /// <summary>
    /// Gets or sets the maximum number of entries accepted in one reading
    /// progress batch request.
    /// </summary>
    public int MaxProgressBatchSize { get; set; } = ReadingProgressValidator.MaxBatchSize;

    /// <summary>
    /// Gets or sets the maximum number of entries accepted in one client data
    /// blob batch request.
    /// </summary>
    public int MaxBlobBatchSize { get; set; } = ClientDataBlobValidator.MaxBatchSize;

    /// <summary>
    /// Gets or sets the maximum UTF-8 size in bytes of a client data blob JSON payload.
    /// </summary>
    public int MaxBlobBytes { get; set; } = ClientDataBlobValidator.MaxBlobBytes;

    /// <summary>
    /// Gets the effective inactivity timeout, falling back to the default for
    /// non-positive values and clamping to the documented range.
    /// </summary>
    /// <returns>Positive inactivity timeout.</returns>
    public TimeSpan GetInactiveSessionTimeout()
    {
        var minutes = InactiveSessionTimeoutMinutes <= 0
            ? DefaultInactiveSessionTimeoutMinutes
            : InactiveSessionTimeoutMinutes;
        minutes = Math.Clamp(minutes, MinInactiveSessionTimeoutMinutes, MaxInactiveSessionTimeoutMinutes);
        return TimeSpan.FromMinutes(minutes);
    }

    /// <summary>
    /// Gets the effective annotation sync batch limit.
    /// </summary>
    /// <returns>Positive batch limit.</returns>
    public int GetEffectiveMaxAnnotationChangesPerSync() =>
        ClampLimit(MaxAnnotationChangesPerSync, MaxConfiguredBatchSize, AnnotationValidator.MaxChangesPerSync);

    /// <summary>
    /// Gets the effective reading progress batch limit.
    /// </summary>
    /// <returns>Positive batch limit.</returns>
    public int GetEffectiveMaxProgressBatchSize() =>
        ClampLimit(MaxProgressBatchSize, MaxConfiguredBatchSize, ReadingProgressValidator.MaxBatchSize);

    /// <summary>
    /// Gets the effective client data blob batch limit.
    /// </summary>
    /// <returns>Positive batch limit.</returns>
    public int GetEffectiveMaxBlobBatchSize() =>
        ClampLimit(MaxBlobBatchSize, MaxConfiguredBatchSize, ClientDataBlobValidator.MaxBatchSize);

    /// <summary>
    /// Gets the effective maximum blob JSON size in UTF-8 bytes.
    /// </summary>
    /// <returns>Positive byte limit.</returns>
    public int GetEffectiveMaxBlobBytes()
    {
        if (MaxBlobBytes <= 0)
        {
            return ClientDataBlobValidator.MaxBlobBytes;
        }

        return Math.Clamp(MaxBlobBytes, MinConfiguredBlobBytes, MaxConfiguredBlobBytes);
    }

    private static int ClampLimit(int value, int max, int fallback)
    {
        if (value <= 0)
        {
            return fallback;
        }

        return Math.Clamp(value, MinConfiguredBatchSize, max);
    }
}
