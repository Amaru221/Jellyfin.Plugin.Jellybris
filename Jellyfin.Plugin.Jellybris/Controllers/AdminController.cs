using System.Security.Cryptography;
using Jellyfin.Plugin.Jellybris.Configuration;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Jellyfin.Plugin.Jellybris.Validation;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Jellybris.Controllers;

/// <summary>
/// Administrator-only REST API backing the Jellybris plugin dashboard page:
/// plugin/ABI status, module toggles, limits, session timeout, database
/// diagnostics, backup and restore.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("Jellybris/Admin")]
public sealed class AdminController : ControllerBase
{
    private const int MaxRestoreBytes = 256 * 1024 * 1024;

    private readonly IAdminStore _store;
    private readonly PluginConfigurationStore _configuration;
    private readonly PluginInfoService _pluginInfo;
    private readonly IUserManager? _userManager;
    private readonly ReadingStatisticsService? _statisticsService;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminController"/> class.
    /// </summary>
    /// <param name="store">Administrative database store.</param>
    /// <param name="configuration">Plugin configuration store.</param>
    /// <param name="pluginInfo">Plugin metadata service.</param>
    /// <param name="userManager">Optional Jellyfin user manager for resolving usernames.</param>
    /// <param name="statisticsService">Optional per-user reading statistics service.</param>
    public AdminController(
        IAdminStore store,
        PluginConfigurationStore configuration,
        PluginInfoService pluginInfo,
        IUserManager? userManager = null,
        ReadingStatisticsService? statisticsService = null)
    {
        _store = store;
        _configuration = configuration;
        _pluginInfo = pluginInfo;
        _userManager = userManager;
        _statisticsService = statisticsService
            ?? (store is IReadingSessionStore sessions && store is IReadingProgressStore progress
                ? new ReadingStatisticsService(sessions, progress)
                : null);
    }

    /// <summary>
    /// Serves the standalone admin UI document loaded by the dashboard iframe.
    /// It contains only static HTML/CSS/JS; all data endpoints remain protected.
    /// </summary>
    /// <returns>Embedded admin UI HTML document.</returns>
    [HttpGet("Ui")]
    [AllowAnonymous]
    public IActionResult GetUi()
    {
        Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
        Response.Headers["Pragma"] = "no-cache";
        Response.Headers["Expires"] = "0";
        var assembly = typeof(Plugin).Assembly;
        using var stream = assembly.GetManifestResourceStream(Plugin.AdminUiResource);
        if (stream is null)
        {
            return NotFound();
        }

        using var reader = new StreamReader(stream);
        return Content(reader.ReadToEnd(), "text/html; charset=utf-8");
    }

    /// <summary>
    /// Gets plugin status, module toggles, effective limits and database diagnostics.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Admin diagnostics/status payload.</returns>
    [HttpGet("Status")]
    public async Task<ActionResult<AdminStatusDto>> GetStatus(
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await BuildStatusAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            return ServerError("status_failed", $"No se pudo obtener el estado del plugin: {exception.Message}");
        }
    }

    /// <summary>
    /// Updates module toggles, limits and/or the session inactivity timeout.
    /// Omitted fields keep their current values. Returns the updated status.
    /// </summary>
    /// <param name="request">Partial configuration update.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Updated admin status/configuration.</returns>
    [HttpPut("Configuration")]
    public async Task<ActionResult<AdminStatusDto>> UpdateConfiguration(
        [FromBody] AdminConfigurationUpdateRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return ValidationError("Request body is required.");
        }

        var current = _configuration.GetConfiguration();
        var updated = new PluginConfiguration
        {
            AnnotationsEnabled = request.AnnotationsEnabled ?? current.AnnotationsEnabled,
            ReadingProgressEnabled = request.ReadingProgressEnabled ?? current.ReadingProgressEnabled,
            ClientDataBlobsEnabled = request.ClientDataBlobsEnabled ?? current.ClientDataBlobsEnabled,
            ReadingSessionsEnabled = request.ReadingSessionsEnabled ?? current.ReadingSessionsEnabled,
            StatisticsEnabled = request.StatisticsEnabled ?? current.StatisticsEnabled,
            FavoritesEnabled = request.FavoritesEnabled ?? current.FavoritesEnabled,
            InactiveSessionTimeoutMinutes = current.InactiveSessionTimeoutMinutes,
            MaxAnnotationChangesPerSync = current.MaxAnnotationChangesPerSync,
            MaxProgressBatchSize = current.MaxProgressBatchSize,
            MaxBlobBatchSize = current.MaxBlobBatchSize,
            MaxBlobBytes = current.MaxBlobBytes
        };
        updated.InactiveSessionTimeoutMinutes = current.InactiveSessionTimeoutMinutes;
        updated.MaxAnnotationChangesPerSync = current.MaxAnnotationChangesPerSync;
        updated.MaxProgressBatchSize = current.MaxProgressBatchSize;
        updated.MaxBlobBatchSize = current.MaxBlobBatchSize;
        updated.MaxBlobBytes = current.MaxBlobBytes;

        if (request.InactiveSessionTimeoutMinutes is int timeout)
        {
            if (timeout < PluginConfiguration.MinInactiveSessionTimeoutMinutes ||
                timeout > PluginConfiguration.MaxInactiveSessionTimeoutMinutes)
            {
                return ValidationError(
                    $"InactiveSessionTimeoutMinutes must be between {PluginConfiguration.MinInactiveSessionTimeoutMinutes} and {PluginConfiguration.MaxInactiveSessionTimeoutMinutes}.");
            }

            updated.InactiveSessionTimeoutMinutes = timeout;
        }

        if (request.MaxAnnotationChangesPerSync is int annotationBatch)
        {
            if (annotationBatch < PluginConfiguration.MinConfiguredBatchSize ||
                annotationBatch > PluginConfiguration.MaxConfiguredBatchSize)
            {
                return ValidationError(
                    $"MaxAnnotationChangesPerSync must be between {PluginConfiguration.MinConfiguredBatchSize} and {PluginConfiguration.MaxConfiguredBatchSize}.");
            }

            updated.MaxAnnotationChangesPerSync = annotationBatch;
        }

        if (request.MaxProgressBatchSize is int progressBatch)
        {
            if (progressBatch < PluginConfiguration.MinConfiguredBatchSize ||
                progressBatch > PluginConfiguration.MaxConfiguredBatchSize)
            {
                return ValidationError(
                    $"MaxProgressBatchSize must be between {PluginConfiguration.MinConfiguredBatchSize} and {PluginConfiguration.MaxConfiguredBatchSize}.");
            }

            updated.MaxProgressBatchSize = progressBatch;
        }

        if (request.MaxBlobBatchSize is int blobBatch)
        {
            if (blobBatch < PluginConfiguration.MinConfiguredBatchSize ||
                blobBatch > PluginConfiguration.MaxConfiguredBatchSize)
            {
                return ValidationError(
                    $"MaxBlobBatchSize must be between {PluginConfiguration.MinConfiguredBatchSize} and {PluginConfiguration.MaxConfiguredBatchSize}.");
            }

            updated.MaxBlobBatchSize = blobBatch;
        }

        if (request.MaxBlobBytes is int blobBytes)
        {
            if (blobBytes < PluginConfiguration.MinConfiguredBlobBytes ||
                blobBytes > PluginConfiguration.MaxConfiguredBlobBytes)
            {
                return ValidationError(
                    $"MaxBlobBytes must be between {PluginConfiguration.MinConfiguredBlobBytes} and {PluginConfiguration.MaxConfiguredBlobBytes}.");
            }

            updated.MaxBlobBytes = blobBytes;
        }

        try
        {
            _configuration.SaveConfiguration(updated);
        }
        catch (Exception exception)
        {
            return ServerError(
                "configuration_save_failed",
                $"No se pudo guardar la configuracion del plugin: {exception.Message}");
        }

        try
        {
            return Ok(await BuildStatusAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            return ServerError("status_failed", $"No se pudo obtener el estado del plugin: {exception.Message}");
        }
    }

    /// <summary>
    /// Creates a consistent SQLite backup and returns it base64 encoded with SHA-256.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Backup payload for download.</returns>
    [HttpGet("Backup")]
    public async Task<ActionResult<AdminBackupDto>> Backup(
        CancellationToken cancellationToken = default)
    {
        var tempPath = Path.Combine(
            Path.GetTempPath(),
            "jellybris-admin-backup-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await _store.CreateBackupAsync(tempPath, cancellationToken).ConfigureAwait(false);
            var bytes = await System.IO.File.ReadAllBytesAsync(tempPath, cancellationToken).ConfigureAwait(false);
            var database = await _store.GetDatabaseDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
            var createdAt = DateTime.UtcNow;
            var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            return Ok(new AdminBackupDto
            {
                FileName = $"jellybris-backup-{createdAt:yyyyMMdd-HHmmss}.db",
                SizeBytes = bytes.Length,
                Sha256 = sha256,
                CreatedAt = createdAt,
                PluginVersion = _pluginInfo.Version.ToString(4),
                SchemaVersion = database.SchemaVersion,
                ContentBase64 = Convert.ToBase64String(bytes)
            });
        }
        catch (Exception exception)
        {
            return ServerError("backup_failed", $"No se pudo crear el backup: {exception.Message}");
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    /// <summary>
    /// Restores a SQLite backup after validating base64, optional SHA-256,
    /// SQLite integrity and schema compatibility.
    /// </summary>
    /// <param name="request">Restore payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Restore result and post-restore database diagnostics.</returns>
    [HttpPost("Restore")]
    public async Task<ActionResult<AdminRestoreResultDto>> Restore(
        [FromBody] AdminRestoreRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.ContentBase64))
        {
            return ValidationError("contentBase64 is required.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(request.ContentBase64!.Trim());
        }
        catch (FormatException)
        {
            return ValidationError("contentBase64 must be valid base64.");
        }

        if (bytes.Length == 0)
        {
            return ValidationError("Backup content is empty.");
        }

        if (bytes.Length > MaxRestoreBytes)
        {
            return ValidationError($"Backup is too large (max {MaxRestoreBytes} bytes).");
        }

        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(request.Sha256) &&
            !string.Equals(request.Sha256.Trim(), sha256, StringComparison.OrdinalIgnoreCase))
        {
            return ValidationError("sha256_mismatch: backup SHA-256 does not match the uploaded content.");
        }

        var tempPath = Path.Combine(
            Path.GetTempPath(),
            "jellybris-admin-restore-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await System.IO.File.WriteAllBytesAsync(tempPath, bytes, cancellationToken).ConfigureAwait(false);
            await _store.RestoreBackupAsync(tempPath, cancellationToken).ConfigureAwait(false);
            var database = await _store.GetDatabaseDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
            return Ok(new AdminRestoreResultDto
            {
                Restored = true,
                Sha256 = sha256,
                SizeBytes = bytes.Length,
                Database = database
            });
        }
        catch (InvalidDataException exception)
        {
            return ValidationError($"Backup invalido: {exception.Message}");
        }
        catch (InvalidOperationException exception)
        {
            return ValidationError($"Backup invalido: {exception.Message}");
        }
        catch (Exception exception)
        {
            return ServerError("restore_failed", $"No se pudo restaurar el backup: {exception.Message}");
        }
        finally
        {
            TryDeleteFile(tempPath);
        }
    }

    /// <summary>
    /// Lists Jellyfin users combined with Jellybris per-user data counts.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Users known to Jellyfin or present in the plugin database.</returns>
    [HttpGet("Users")]
    public async Task<ActionResult<AdminUserListDto>> GetUsers(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var counts = await _store.GetAllUserDataCountsAsync(cancellationToken).ConfigureAwait(false);
            var summaries = new Dictionary<Guid, AdminUserSummaryDto>();
            if (_userManager is not null)
            {
                foreach (var user in _userManager.GetUsers())
                {
                    counts.TryGetValue(user.Id, out var userCounts);
                    summaries[user.Id] = new AdminUserSummaryDto
                    {
                        UserId = user.Id,
                        UserName = string.IsNullOrWhiteSpace(user.Username)
                            ? user.Id.ToString("D")
                            : user.Username,
                        Counts = userCounts ?? new AdminUserCountsDto()
                    };
                }
            }

            foreach (var pair in counts)
            {
                if (summaries.ContainsKey(pair.Key)) continue;
                summaries[pair.Key] = new AdminUserSummaryDto
                {
                    UserId = pair.Key,
                    UserName = pair.Key.ToString("D"),
                    Counts = pair.Value
                };
            }

            return Ok(new AdminUserListDto
            {
                Items = summaries.Values
                    .OrderBy(item => item.UserName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(item => item.UserId)
                    .ToList()
            });
        }
        catch (Exception exception)
        {
            return ServerError("users_failed", $"No se pudo obtener la lista de usuarios: {exception.Message}");
        }
    }

    /// <summary>
    /// Gets a per-user summary with counts and reading statistics.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user summary and statistics.</returns>
    [HttpGet("Users/{userId}/Summary")]
    public async Task<ActionResult<AdminUserDetailDto>> GetUserSummary(
        [FromRoute] string userId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        try
        {
            var counts = await _store.GetUserDataCountsAsync(parsedUserId, cancellationToken).ConfigureAwait(false);
            var statistics = _statisticsService is null
                ? new ReadingStatisticsDto()
                : await _statisticsService.GetStatisticsAsync(parsedUserId, cancellationToken).ConfigureAwait(false);
            return Ok(new AdminUserDetailDto
            {
                User = new AdminUserSummaryDto
                {
                    UserId = parsedUserId,
                    UserName = ResolveUserName(parsedUserId),
                    Counts = counts
                },
                Statistics = statistics
            });
        }
        catch (Exception exception)
        {
            return ServerError("user_summary_failed", $"No se pudo obtener el resumen del usuario: {exception.Message}");
        }
    }

    /// <summary>
    /// Lists every annotation owned by one user, including tombstones.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's annotations.</returns>
    [HttpGet("Users/{userId}/Annotations")]
    public async Task<ActionResult<IReadOnlyList<AnnotationDto>>> GetUserAnnotations(
        [FromRoute] string userId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        var records = await _store.ListUserAnnotationsAsync(parsedUserId, true, cancellationToken)
            .ConfigureAwait(false);
        return Ok(records.Select(AnnotationDto.FromRecord).ToList());
    }

    /// <summary>
    /// Lists every reading progress row owned by one user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's reading progress rows.</returns>
    [HttpGet("Users/{userId}/Progress")]
    public async Task<ActionResult<IReadOnlyList<ReadingProgressDto>>> GetUserProgress(
        [FromRoute] string userId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        var records = await _store.ListUserProgressAsync(parsedUserId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(records.Select(ReadingProgressDto.FromRecord).ToList());
    }

    /// <summary>
    /// Lists every favorite record owned by one user, including tombstones.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's favorite rows.</returns>
    [HttpGet("Users/{userId}/Favorites")]
    public async Task<ActionResult<IReadOnlyList<FavoriteDto>>> GetUserFavorites(
        [FromRoute] string userId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        var records = await _store.ListUserFavoritesAsync(parsedUserId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(records.Select(FavoriteDto.FromRecord).ToList());
    }

    /// <summary>
    /// Lists every reading session owned by one user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's reading sessions.</returns>
    [HttpGet("Users/{userId}/Sessions")]
    public async Task<ActionResult<IReadOnlyList<ReadingSessionDto>>> GetUserSessions(
        [FromRoute] string userId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        var records = await _store.ListUserSessionsAsync(parsedUserId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(records.Select(ReadingSessionDto.FromRecord).ToList());
    }

    /// <summary>
    /// Lists every client data blob owned by one user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's blobs, including achievements/ratings/settings.</returns>
    [HttpGet("Users/{userId}/Blobs")]
    public async Task<ActionResult<IReadOnlyList<AdminUserBlobDto>>> GetUserBlobs(
        [FromRoute] string userId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        var records = await _store.ListUserBlobsAsync(parsedUserId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(records.Select(record =>
        {
            var dto = ClientDataBlobDto.FromRecord(record);
            return new AdminUserBlobDto
            {
                ItemId = dto.ItemId,
                Kind = ClassifyBlob(dto.ItemId),
                Data = dto.Data,
                DeviceId = dto.DeviceId,
                UpdatedAt = dto.UpdatedAt,
                ServerUpdatedAt = dto.ServerUpdatedAt,
                Revision = dto.Revision
            };
        }).ToList());
    }

    /// <summary>
    /// Gets reading statistics for one user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's statistics.</returns>
    [HttpGet("Users/{userId}/Statistics")]
    public async Task<ActionResult<ReadingStatisticsDto>> GetUserStatistics(
        [FromRoute] string userId,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        if (_statisticsService is null)
        {
            return Ok(new ReadingStatisticsDto());
        }

        return Ok(await _statisticsService.GetStatisticsAsync(parsedUserId, cancellationToken)
            .ConfigureAwait(false));
    }

    /// <summary>
    /// Deletes one module's data for a user, optionally filtered by item id.
    /// Supported modules: annotations, progress, blobs, sessions, favorites,
    /// achievements, ratings, settings and all.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="module">Module name to clear.</param>
    /// <param name="itemId">Optional library item identifier filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of deleted rows.</returns>
    [HttpDelete("Users/{userId}/{module}")]
    public async Task<ActionResult<AdminUserDeleteResultDto>> DeleteUserData(
        [FromRoute] string userId,
        [FromRoute] string module,
        [FromQuery] string? itemId = null,
        CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(userId, out var parsedUserId))
        {
            return ValidationError("userId must be a valid GUID.");
        }

        var normalized = (module ?? string.Empty).Trim().ToLowerInvariant();
        var storeModule = normalized;
        string? reservedItemId = null;
        switch (normalized)
        {
            case "annotations":
            case "progress":
            case "blobs":
            case "sessions":
            case "favorites":
            case "all":
                break;
            case "achievements":
                storeModule = "blobs";
                reservedItemId = BlobsController.AchievementsGlobalItemId.ToString("D");
                break;
            case "ratings":
                storeModule = "blobs";
                reservedItemId = BlobsController.RatingsGlobalItemId.ToString("D");
                break;
            case "settings":
                storeModule = "blobs";
                reservedItemId = BlobsController.GlobalSettingsItemId.ToString("D");
                break;
            default:
                return ValidationError(
                    "module must be one of: annotations, progress, blobs, sessions, favorites, achievements, ratings, settings, all.");
        }

        if (normalized == "all" && !string.IsNullOrWhiteSpace(itemId))
        {
            return ValidationError("itemId is not supported when deleting all user data.");
        }

        try
        {
            var filter = reservedItemId
                ?? (string.IsNullOrWhiteSpace(itemId) ? null : itemId!.Trim());
            var deleted = await _store.DeleteUserDataAsync(parsedUserId, storeModule, filter, cancellationToken)
                .ConfigureAwait(false);
            return Ok(new AdminUserDeleteResultDto
            {
                UserId = parsedUserId,
                Module = normalized,
                DeletedCount = deleted
            });
        }
        catch (ArgumentException exception)
        {
            return ValidationError(exception.Message);
        }
        catch (Exception exception)
        {
            return ServerError("user_delete_failed", $"No se pudieron borrar los datos del usuario: {exception.Message}");
        }
    }

    private string ResolveUserName(Guid userId)
    {
        if (_userManager is null) return userId.ToString("D");
        try
        {
            var user = _userManager.GetUserById(userId);
            if (user is not null && !string.IsNullOrWhiteSpace(user.Username))
            {
                return user.Username;
            }
        }
        catch
        {
            // Fall back to the identifier when the user cannot be resolved.
        }
        return userId.ToString("D");
    }

    private static string ClassifyBlob(string itemId)
    {
        if (!Guid.TryParse(itemId, out var guid)) return "item";
        if (guid == BlobsController.GlobalSettingsItemId) return "settings";
        if (guid == BlobsController.AchievementsGlobalItemId) return "achievements";
        if (guid == BlobsController.RatingsGlobalItemId) return "ratings";
        return "item";
    }

    private async Task<AdminStatusDto> BuildStatusAsync(CancellationToken cancellationToken)
    {
        var config = _configuration.GetConfiguration();
        var database = await _store.GetDatabaseDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        var effectiveTimeout = config.GetInactiveSessionTimeout();
        var abiCompatible = _pluginInfo.AbiCompatible;
        return new AdminStatusDto
        {
            PluginId = _pluginInfo.Id.ToString("D"),
            PluginName = _pluginInfo.Name,
            PluginVersion = _pluginInfo.Version.ToString(4),
            Status = abiCompatible ? "Active" : "UnsupportedAbi",
            TargetAbi = _pluginInfo.TargetAbi,
            MinServerVersion = _pluginInfo.MinServerVersion,
            MaxServerVersion = _pluginInfo.MaxServerVersion,
            TestedServerVersion = _pluginInfo.TestedServerVersion,
            RuntimeVersion = _pluginInfo.RuntimeVersion,
            AbiCompatible = abiCompatible,
            CompatibilityNote = abiCompatible
                ? $"Compatible con Jellyfin {_pluginInfo.MinServerVersion}-{_pluginInfo.MaxServerVersion} (probado en {_pluginInfo.TestedServerVersion})."
                : $"Runtime .NET {_pluginInfo.RuntimeVersion} no cumple el ABI net10.0 requerido por el plugin.",
            Configuration = new AdminConfigurationDto
            {
                AnnotationsEnabled = config.AnnotationsEnabled,
                ReadingProgressEnabled = config.ReadingProgressEnabled,
                ClientDataBlobsEnabled = config.ClientDataBlobsEnabled,
                ReadingSessionsEnabled = config.ReadingSessionsEnabled,
                StatisticsEnabled = config.StatisticsEnabled,
                FavoritesEnabled = config.FavoritesEnabled,
                InactiveSessionTimeoutMinutes = (int)effectiveTimeout.TotalMinutes,
                MaxAnnotationChangesPerSync = config.GetEffectiveMaxAnnotationChangesPerSync(),
                MaxProgressBatchSize = config.GetEffectiveMaxProgressBatchSize(),
                MaxBlobBatchSize = config.GetEffectiveMaxBlobBatchSize(),
                MaxBlobBytes = config.GetEffectiveMaxBlobBytes()
            },
            Limits = new AdminLimitsDto
            {
                MaxAnnotationChangesPerSync = config.GetEffectiveMaxAnnotationChangesPerSync(),
                MaxProgressBatchSize = config.GetEffectiveMaxProgressBatchSize(),
                MaxBlobBatchSize = config.GetEffectiveMaxBlobBatchSize(),
                MaxBlobBytes = config.GetEffectiveMaxBlobBytes(),
                MaxNoteLength = AnnotationValidator.MaxNoteLength,
                MaxSelectedTextLength = AnnotationValidator.MaxSelectedTextLength,
                MaxCfiLength = AnnotationValidator.MaxCfiLength,
                MaxPositionLength = ReadingProgressValidator.MaxPositionLength,
                MaxChapterTitleLength = ReadingProgressValidator.MaxChapterTitleLength,
                MaxDeviceIdLength = ReadingProgressValidator.MaxDeviceIdLength
            },
            EffectiveInactiveSessionTimeoutMinutes = (int)effectiveTimeout.TotalMinutes,
            Database = database
        };
    }

    private BadRequestObjectResult ValidationError(string message) =>
        BadRequest(new ApiErrorResponse
        {
            Code = "validation_error",
            Message = message
        });

    private ObjectResult ServerError(string code, string message) =>
        StatusCode(
            StatusCodes.Status500InternalServerError,
            new ApiErrorResponse
            {
                Code = code,
                Message = message
            });

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (System.IO.File.Exists(path))
            {
                System.IO.File.Delete(path);
            }
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }
}
