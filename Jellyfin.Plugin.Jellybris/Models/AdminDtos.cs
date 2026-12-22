using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.Jellybris.Models;

/// <summary>
/// Database diagnostics exposed to Jellyfin administrators.
/// </summary>
public sealed class AdminDatabaseDiagnosticsDto
{
    /// <summary>
    /// Gets or sets the main SQLite database file size in bytes.
    /// </summary>
    public long DatabaseSizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the SQLite WAL file size in bytes.
    /// </summary>
    public long WalSizeBytes { get; set; }

    /// <summary>
    /// Gets or sets the SQLite shared-memory file size in bytes.
    /// </summary>
    public long ShmSizeBytes { get; set; }

    /// <summary>
    /// Gets the total bytes used by the database plus WAL/SHM sidecar files.
    /// </summary>
    public long TotalSizeBytes => DatabaseSizeBytes + WalSizeBytes + ShmSizeBytes;

    /// <summary>
    /// Gets or sets the current SQLite schema version (<c>user_version</c>).
    /// </summary>
    public int SchemaVersion { get; set; }

    /// <summary>
    /// Gets or sets the latest schema version supported by the plugin.
    /// </summary>
    public int CurrentSchemaVersion { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether <c>PRAGMA integrity_check</c> is ok.
    /// </summary>
    public bool IntegrityOk { get; set; }

    /// <summary>
    /// Gets or sets the number of stored annotations (including tombstones).
    /// </summary>
    public int AnnotationsCount { get; set; }

    /// <summary>
    /// Gets or sets the number of stored reading progress rows.
    /// </summary>
    public int ReadingProgressCount { get; set; }

    /// <summary>
    /// Gets or sets the number of stored opaque client data blobs.
    /// </summary>
    public int ClientDataBlobsCount { get; set; }

    /// <summary>
    /// Gets or sets the number of stored reading sessions.
    /// </summary>
    public int ReadingSessionsCount { get; set; }

    /// <summary>
    /// Gets or sets the number of currently active reading sessions.
    /// </summary>
    public int ActiveReadingSessionsCount { get; set; }

    /// <summary>
    /// Gets or sets the number of stored favorite records (including tombstones).
    /// </summary>
    public int FavoritesCount { get; set; }
}

/// <summary>
/// Effective limits enforced by the plugin endpoints.
/// </summary>
public sealed class AdminLimitsDto
{
    /// <summary>Gets or sets the maximum annotation changes per sync.</summary>
    public int MaxAnnotationChangesPerSync { get; set; }

    /// <summary>Gets or sets the maximum entries per progress batch.</summary>
    public int MaxProgressBatchSize { get; set; }

    /// <summary>Gets or sets the maximum entries per client data blob batch.</summary>
    public int MaxBlobBatchSize { get; set; }

    /// <summary>Gets or sets the maximum blob JSON size in UTF-8 bytes.</summary>
    public int MaxBlobBytes { get; set; }

    /// <summary>Gets or sets the maximum note length.</summary>
    public int MaxNoteLength { get; set; }

    /// <summary>Gets or sets the maximum selected text length.</summary>
    public int MaxSelectedTextLength { get; set; }

    /// <summary>Gets or sets the maximum EPUB CFI length.</summary>
    public int MaxCfiLength { get; set; }

    /// <summary>Gets or sets the maximum position token length.</summary>
    public int MaxPositionLength { get; set; }

    /// <summary>Gets or sets the maximum chapter title length.</summary>
    public int MaxChapterTitleLength { get; set; }

    /// <summary>Gets or sets the maximum device identifier length.</summary>
    public int MaxDeviceIdLength { get; set; }
}

/// <summary>
/// Editable plugin configuration exposed by the admin API.
/// </summary>
public sealed class AdminConfigurationDto
{
    /// <summary>Gets or sets whether annotations are enabled.</summary>
    public bool AnnotationsEnabled { get; set; }

    /// <summary>Gets or sets whether reading progress is enabled.</summary>
    public bool ReadingProgressEnabled { get; set; }

    /// <summary>Gets or sets whether client data blobs are enabled.</summary>
    public bool ClientDataBlobsEnabled { get; set; }

    /// <summary>Gets or sets whether reading sessions are enabled.</summary>
    public bool ReadingSessionsEnabled { get; set; }

    /// <summary>Gets or sets whether statistics are enabled.</summary>
    public bool StatisticsEnabled { get; set; }

    /// <summary>Gets or sets whether favorites are enabled.</summary>
    public bool FavoritesEnabled { get; set; }

    /// <summary>Gets or sets the inactivity timeout in minutes.</summary>
    public int InactiveSessionTimeoutMinutes { get; set; }

    /// <summary>Gets or sets the configured annotation sync batch limit.</summary>
    public int MaxAnnotationChangesPerSync { get; set; }

    /// <summary>Gets or sets the configured progress batch limit.</summary>
    public int MaxProgressBatchSize { get; set; }

    /// <summary>Gets or sets the configured blob batch limit.</summary>
    public int MaxBlobBatchSize { get; set; }

    /// <summary>Gets or sets the configured max blob JSON bytes.</summary>
    public int MaxBlobBytes { get; set; }
}

/// <summary>
/// Partial configuration update request from the admin page. Omitted
/// (<c>null</c>) values keep the current configuration.
/// </summary>
public sealed class AdminConfigurationUpdateRequest
{
    /// <summary>Gets or sets the annotations module toggle.</summary>
    public bool? AnnotationsEnabled { get; set; }

    /// <summary>Gets or sets the reading progress module toggle.</summary>
    public bool? ReadingProgressEnabled { get; set; }

    /// <summary>Gets or sets the client data blobs module toggle.</summary>
    public bool? ClientDataBlobsEnabled { get; set; }

    /// <summary>Gets or sets the reading sessions module toggle.</summary>
    public bool? ReadingSessionsEnabled { get; set; }

    /// <summary>Gets or sets the statistics module toggle.</summary>
    public bool? StatisticsEnabled { get; set; }

    /// <summary>Gets or sets the favorites module toggle.</summary>
    public bool? FavoritesEnabled { get; set; }

    /// <summary>Gets or sets the inactivity timeout in minutes.</summary>
    public int? InactiveSessionTimeoutMinutes { get; set; }

    /// <summary>Gets or sets the annotation sync batch limit.</summary>
    public int? MaxAnnotationChangesPerSync { get; set; }

    /// <summary>Gets or sets the progress batch limit.</summary>
    public int? MaxProgressBatchSize { get; set; }

    /// <summary>Gets or sets the blob batch limit.</summary>
    public int? MaxBlobBatchSize { get; set; }

    /// <summary>Gets or sets the max blob JSON bytes.</summary>
    public int? MaxBlobBytes { get; set; }
}

/// <summary>
/// Complete admin diagnostics/status response.
/// </summary>
public sealed class AdminStatusDto
{
    /// <summary>Gets or sets the plugin id.</summary>
    public string PluginId { get; set; } = string.Empty;

    /// <summary>Gets or sets the plugin name.</summary>
    public string PluginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the plugin version.</summary>
    public string PluginVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the plugin status.</summary>
    public string Status { get; set; } = "Active";

    /// <summary>Gets or sets the target Jellyfin ABI version.</summary>
    public string TargetAbi { get; set; } = string.Empty;

    /// <summary>Gets or sets the minimum Jellyfin server version.</summary>
    public string MinServerVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the maximum Jellyfin server version.</summary>
    public string MaxServerVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the tested Jellyfin server version.</summary>
    public string TestedServerVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the .NET runtime version running the plugin.</summary>
    public string RuntimeVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets a compatibility/status note for administrators.</summary>
    public string CompatibilityNote { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the runtime supports the plugin target.</summary>
    public bool AbiCompatible { get; set; }

    /// <summary>Gets or sets the current editable configuration.</summary>
    public AdminConfigurationDto Configuration { get; set; } = new();

    /// <summary>Gets or sets the effective endpoint limits.</summary>
    public AdminLimitsDto Limits { get; set; } = new();

    /// <summary>Gets or sets the effective inactivity timeout in minutes.</summary>
    public int EffectiveInactiveSessionTimeoutMinutes { get; set; }

    /// <summary>Gets or sets the database diagnostics.</summary>
    public AdminDatabaseDiagnosticsDto Database { get; set; } = new();
}

/// <summary>
/// SQLite backup payload for administrators (base64 encoded).
/// </summary>
public sealed class AdminBackupDto
{
    /// <summary>Gets or sets the suggested backup file name.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets the backup size in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Gets or sets the backup SHA-256 (lowercase hex).</summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Gets or sets the backup creation timestamp (UTC ISO-8601).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>Gets or sets the plugin version that created the backup.</summary>
    public string PluginVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the database schema version of the backup.</summary>
    public int SchemaVersion { get; set; }

    /// <summary>Gets or sets the base64 encoded SQLite database bytes.</summary>
    public string ContentBase64 { get; set; } = string.Empty;
}

/// <summary>
/// Restore request with a base64 encoded SQLite backup.
/// </summary>
public sealed class AdminRestoreRequest
{
    /// <summary>Gets or sets the base64 encoded SQLite database bytes.</summary>
    public string? ContentBase64 { get; set; }

    /// <summary>Gets or sets an optional expected SHA-256 (lowercase hex).</summary>
    public string? Sha256 { get; set; }
}

/// <summary>
/// Restore result returned to the admin page.
/// </summary>
public sealed class AdminRestoreResultDto
{
    /// <summary>Gets or sets a value indicating whether the restore completed.</summary>
    public bool Restored { get; set; }

    /// <summary>Gets or sets the restored backup SHA-256.</summary>
    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Gets or sets the restored backup size in bytes.</summary>
    public long SizeBytes { get; set; }

    /// <summary>Gets or sets the database diagnostics after restore.</summary>
    public AdminDatabaseDiagnosticsDto Database { get; set; } = new();
}

/// <summary>
/// Per-user row counts exposed to administrators.
/// </summary>
public sealed class AdminUserCountsDto
{
    /// <summary>Gets or sets the number of stored annotations (including tombstones).</summary>
    public int AnnotationsCount { get; set; }

    /// <summary>Gets or sets the number of stored reading progress rows.</summary>
    public int ReadingProgressCount { get; set; }

    /// <summary>Gets or sets the number of stored client data blobs.</summary>
    public int ClientDataBlobsCount { get; set; }

    /// <summary>Gets or sets the number of stored reading sessions.</summary>
    public int ReadingSessionsCount { get; set; }

    /// <summary>Gets or sets the number of currently active reading sessions.</summary>
    public int ActiveReadingSessionsCount { get; set; }

    /// <summary>Gets or sets the number of stored favorite records (including tombstones).</summary>
    public int FavoritesCount { get; set; }
}

/// <summary>
/// Jellyfin user combined with Jellybris data counts.
/// </summary>
public sealed class AdminUserSummaryDto
{
    /// <summary>Gets or sets the Jellyfin user identifier.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the Jellyfin username.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the per-user data counts.</summary>
    public AdminUserCountsDto Counts { get; set; } = new();
}

/// <summary>
/// List of users visible to the plugin administrator.
/// </summary>
public sealed class AdminUserListDto
{
    /// <summary>Gets or sets the users ordered by username.</summary>
    public IReadOnlyList<AdminUserSummaryDto> Items { get; set; } = Array.Empty<AdminUserSummaryDto>();
}

/// <summary>
/// Detailed administrator view for one user.
/// </summary>
public sealed class AdminUserDetailDto
{
    /// <summary>Gets or sets the user summary.</summary>
    public AdminUserSummaryDto User { get; set; } = new();

    /// <summary>Gets or sets the computed reading statistics.</summary>
    public ReadingStatisticsDto Statistics { get; set; } = new();
}

/// <summary>
/// Administrator representation of one opaque client data blob.
/// </summary>
public sealed class AdminUserBlobDto
{
    /// <summary>Gets or sets the blob item identifier (library item or reserved global GUID).</summary>
    public string ItemId { get; set; } = string.Empty;

    /// <summary>Gets or sets a friendly classification for reserved global blobs.</summary>
    public string Kind { get; set; } = "item";

    /// <summary>Gets or sets the opaque JSON payload.</summary>
    public JsonElement Data { get; set; }

    /// <summary>Gets or sets the device identifier associated with the last update.</summary>
    public string DeviceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the client modification timestamp.</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>Gets or sets the last server write timestamp.</summary>
    public DateTime ServerUpdatedAt { get; set; }

    /// <summary>Gets or sets the monotonic server revision.</summary>
    public int Revision { get; set; }
}

/// <summary>
/// Result of deleting one module's data for a user.
/// </summary>
public sealed class AdminUserDeleteResultDto
{
    /// <summary>Gets or sets the affected Jellyfin user identifier.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the normalized module name that was deleted.</summary>
    public string Module { get; set; } = string.Empty;

    /// <summary>Gets or sets the number of deleted rows.</summary>
    public int DeletedCount { get; set; }
}

/// <summary>
/// Per-user synchronization reset marker exposed to clients so they can detect
/// that an administrator wiped the server data and offer to clear local data.
/// </summary>
public sealed class UserSyncStateDto
{
    /// <summary>Gets or sets the Jellyfin user identifier.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets the monotonically increasing data epoch.</summary>
    public int DataEpoch { get; set; }

    /// <summary>Gets or sets when the last full wipe happened (UTC), if any.</summary>
    public DateTime? WipedAt { get; set; }
}
