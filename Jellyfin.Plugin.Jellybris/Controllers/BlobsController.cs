using System.Security.Claims;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Jellyfin.Plugin.Jellybris.Validation;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Jellybris.Controllers;

/// <summary>
/// Authenticated REST API for opaque per-user client data blobs keyed by
/// library item. Blob JSON is stored literally and never interpreted.
/// </summary>
[ApiController]
[Authorize]
[Route("Jellybris/Blobs")]
public sealed class BlobsController : ControllerBase
{
    /// <summary>
    /// Reserved blob key for per-user global client settings that are not tied
    /// to a library item (for example synced reader preferences).
    /// </summary>
    public static readonly Guid GlobalSettingsItemId = Guid.Parse("6a8a7f1e-4b1c-4c3c-9a3a-6a8a7f1e4b1c");

    /// <summary>
    /// Reserved blob key for the synced achievements payload (unlocked phases,
    /// counters and compact daily activity), not tied to a library item.
    /// </summary>
    public static readonly Guid AchievementsGlobalItemId = Guid.Parse("b7c2f1a4-3e5d-4a6b-8c9d-0e1f2a3b4c5d");

    /// <summary>
    /// Reserved blob key for synced per-item user ratings, not tied to a
    /// library item.
    /// </summary>
    public static readonly Guid RatingsGlobalItemId = Guid.Parse("c8d3e2b5-4f6a-4b7c-9d0e-1f2a3b4c5d6e");

    private const string UserIdClaimType = "Jellyfin-UserId";

    private readonly IClientDataBlobStore _store;
    private readonly ILibraryManager _libraryManager;
    private readonly PluginConfigurationStore _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlobsController"/> class.
    /// </summary>
    /// <param name="store">Persistent client data blob store.</param>
    /// <param name="libraryManager">Jellyfin library manager used for item access checks.</param>
    /// <param name="configurationStore">Optional plugin configuration store (defaults to live config).</param>
    public BlobsController(
        IClientDataBlobStore store,
        ILibraryManager libraryManager,
        PluginConfigurationStore? configurationStore = null)
    {
        _store = store;
        _libraryManager = libraryManager;
        _configuration = configurationStore ?? new PluginConfigurationStore();
    }

    private ObjectResult? ModuleDisabled()
    {
        if (_configuration.GetConfiguration().ClientDataBlobsEnabled)
        {
            return null;
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new ApiErrorResponse
            {
                Code = "module_disabled",
                Message = "Jellybris client data blobs module is disabled in the plugin configuration."
            });
    }

    /// <summary>
    /// Gets the authenticated user's client data blob for one library item.
    /// </summary>
    /// <param name="itemId">Jellyfin library item identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored blob, 404 when absent, or 403 without item access.</returns>
    [HttpGet("{itemId}")]
    public async Task<ActionResult<ClientDataBlobDto>> Get(
        [FromRoute] string itemId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        var disabled = ModuleDisabled();
        if (disabled is not null)
        {
            return disabled;
        }

        if (!TryParseItemId(itemId, out var itemGuid))
        {
            return BadRequestError("itemId must be a valid GUID.");
        }

        if (!CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var normalizedItemId = AnnotationValidator.NormalizeGuid(itemId);
        var blob = await _store.GetBlobAsync(userId, normalizedItemId, cancellationToken)
            .ConfigureAwait(false);
        if (blob is null)
        {
            return NotFound(new ApiErrorResponse
            {
                Code = "not_found",
                Message = "Client data blob not found."
            });
        }

        return Ok(ClientDataBlobDto.FromRecord(blob));
    }

    /// <summary>
    /// Creates or updates the authenticated user's client data blob for one
    /// item. Returns 409 Conflict with the current server blob when the supplied
    /// <c>updatedAt</c> is older than the stored one.
    /// </summary>
    /// <param name="itemId">Jellyfin library item identifier.</param>
    /// <param name="request">Blob payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved blob, 409 with current server blob, or an error.</returns>
    [HttpPut("{itemId}")]
    public async Task<ActionResult<ClientDataBlobDto>> Put(
        [FromRoute] string itemId,
        [FromBody] ClientDataBlobUpdateRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        var disabled = ModuleDisabled();
        if (disabled is not null)
        {
            return disabled;
        }

        if (!TryParseItemId(itemId, out var itemGuid))
        {
            return BadRequestError("itemId must be a valid GUID.");
        }

        var configuration = _configuration.GetConfiguration();
        var validationError = ClientDataBlobValidator.Validate(
            request,
            configuration.GetEffectiveMaxBlobBytes());
        if (validationError is not null)
        {
            return BadRequestError(validationError);
        }

        if (!CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var record = ToRecord(userId, AnnotationValidator.NormalizeGuid(itemId), request!);
        var result = await _store.UpsertBlobAsync(record, cancellationToken).ConfigureAwait(false);
        var dto = ClientDataBlobDto.FromRecord(result.Record);
        if (result.Conflict)
        {
            return StatusCode(StatusCodes.Status409Conflict, dto);
        }

        return Ok(dto);
    }

    /// <summary>
    /// Creates or updates client data blobs for up to 100 items in one request.
    /// The batch is validated and access-checked as a whole; per-item stale
    /// <c>updatedAt</c> conflicts are reported in the response without
    /// discarding the valid changes in the same batch.
    /// </summary>
    /// <param name="request">Batch blob payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Per-item outcomes and applied/conflict counts.</returns>
    [HttpPut("batch")]
    public async Task<ActionResult<ClientDataBlobBatchResponse>> PutBatch(
        [FromBody] ClientDataBlobBatchRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        var disabled = ModuleDisabled();
        if (disabled is not null)
        {
            return disabled;
        }

        var configuration = _configuration.GetConfiguration();
        var validationError = ClientDataBlobValidator.ValidateBatch(
            request,
            configuration.GetEffectiveMaxBlobBatchSize(),
            configuration.GetEffectiveMaxBlobBytes());
        if (validationError is not null)
        {
            return BadRequestError(validationError);
        }

        var accessCache = new Dictionary<Guid, bool>();
        var records = new List<ClientDataBlobRecord>(request!.Changes.Count);
        foreach (var entry in request.Changes)
        {
            var itemGuid = Guid.Parse(entry.ItemId.Trim());
            if (!accessCache.TryGetValue(itemGuid, out var canAccess))
            {
                canAccess = CanAccessItem(userId, itemGuid);
                accessCache[itemGuid] = canAccess;
            }

            if (!canAccess)
            {
                return Forbid();
            }

            records.Add(ToRecord(userId, AnnotationValidator.NormalizeGuid(entry.ItemId), entry));
        }

        var writeResults = records.Count == 0
            ? Array.Empty<ClientDataBlobWriteResult>()
            : await _store.UpsertBlobBatchAsync(records, cancellationToken).ConfigureAwait(false);

        var results = new List<ClientDataBlobBatchResult>(writeResults.Count);
        var conflicts = 0;
        foreach (var writeResult in writeResults)
        {
            if (writeResult.Conflict)
            {
                conflicts++;
            }

            results.Add(new ClientDataBlobBatchResult
            {
                ItemId = writeResult.Record.ItemId,
                Conflict = writeResult.Conflict,
                Blob = ClientDataBlobDto.FromRecord(writeResult.Record)
            });
        }

        return Ok(new ClientDataBlobBatchResponse
        {
            Applied = writeResults.Count - conflicts,
            Conflicts = conflicts,
            Results = results
        });
    }

    private static ClientDataBlobRecord ToRecord(
        Guid userId,
        string normalizedItemId,
        ClientDataBlobUpdateRequest request) => new()
    {
        UserId = userId,
        ItemId = normalizedItemId,
        Data = request.Data!.Value.GetRawText(),
        DeviceId = request.DeviceId?.Trim() ?? string.Empty,
        UpdatedAt = request.UpdatedAt is null ? default : EnsureUtc(request.UpdatedAt.Value)
    };

    private static bool TryParseItemId(string? itemId, out Guid itemGuid) =>
        Guid.TryParse(itemId?.Trim(), out itemGuid) && itemGuid != Guid.Empty;

    private BadRequestObjectResult BadRequestError(string message) =>
        BadRequest(new ApiErrorResponse
        {
            Code = "validation_error",
            Message = message
        });

    private bool TryGetAuthenticatedUserId(out Guid userId)
    {
        var principal = HttpContext?.User;
        var claim = principal?.FindFirst(UserIdClaimType) ?? principal?.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim?.Value, out userId) && userId != Guid.Empty;
    }

    private bool CanAccessItem(Guid userId, Guid itemId) =>
        itemId == GlobalSettingsItemId ||
        itemId == AchievementsGlobalItemId ||
        itemId == RatingsGlobalItemId ||
        _libraryManager.GetItemById<BaseItem>(itemId, userId) is not null;

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
