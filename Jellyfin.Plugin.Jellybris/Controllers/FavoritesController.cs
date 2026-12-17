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
/// Authenticated REST API for per-user favorite synchronization across devices.
/// Unfavoriting is stored as a record with <c>isFavorite=false</c> so changes
/// propagate without losing the latest toggle.
/// </summary>
[ApiController]
[Authorize]
[Route("Jellybris/Favorites")]
public sealed class FavoritesController : ControllerBase
{
    private const string UserIdClaimType = "Jellyfin-UserId";

    private readonly IFavoriteStore _store;
    private readonly ILibraryManager _libraryManager;
    private readonly PluginConfigurationStore _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="FavoritesController"/> class.
    /// </summary>
    /// <param name="store">Persistent favorite store.</param>
    /// <param name="libraryManager">Jellyfin library manager used for item access checks.</param>
    /// <param name="configurationStore">Optional plugin configuration store (defaults to live config).</param>
    public FavoritesController(
        IFavoriteStore store,
        ILibraryManager libraryManager,
        PluginConfigurationStore? configurationStore = null)
    {
        _store = store;
        _libraryManager = libraryManager;
        _configuration = configurationStore ?? new PluginConfigurationStore();
    }

    private ObjectResult? ModuleDisabled()
    {
        if (_configuration.GetConfiguration().FavoritesEnabled)
        {
            return null;
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new ApiErrorResponse
            {
                Code = "module_disabled",
                Message = "Jellybris favorites module is disabled in the plugin configuration."
            });
    }

    /// <summary>
    /// Gets every favorite record for the authenticated user, including
    /// unfavorited tombstones ordered by client timestamp.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's favorite records.</returns>
    [HttpGet]
    public async Task<ActionResult<FavoriteListResponse>> List(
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

        var records = await _store.ListFavoritesAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(new FavoriteListResponse
        {
            Items = records.Select(FavoriteDto.FromRecord).ToArray()
        });
    }

    /// <summary>
    /// Gets the authenticated user's favorite state for one library item.
    /// </summary>
    /// <param name="itemId">Jellyfin library item identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored favorite, 404 when absent, or 403 without item access.</returns>
    [HttpGet("{itemId}")]
    public async Task<ActionResult<FavoriteDto>> Get(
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

        var record = await _store.GetFavoriteAsync(
            userId,
            AnnotationValidator.NormalizeGuid(itemId),
            cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return NotFound(new ApiErrorResponse
            {
                Code = "not_found",
                Message = "Favorite state not found."
            });
        }

        return Ok(FavoriteDto.FromRecord(record));
    }

    /// <summary>
    /// Creates or updates the authenticated user's favorite state for one item.
    /// Returns 409 Conflict with the current server state when the supplied
    /// <c>updatedAt</c> is older than the stored one.
    /// </summary>
    /// <param name="itemId">Jellyfin library item identifier.</param>
    /// <param name="request">Favorite payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved favorite, 409 with current server state, or an error.</returns>
    [HttpPut("{itemId}")]
    public async Task<ActionResult<FavoriteDto>> Put(
        [FromRoute] string itemId,
        [FromBody] FavoriteUpdateRequest? request,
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

        var validationError = FavoriteValidator.Validate(request);
        if (validationError is not null)
        {
            return BadRequestError(validationError);
        }

        if (!CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var record = ToRecord(userId, AnnotationValidator.NormalizeGuid(itemId), request!);
        var result = await _store.UpsertFavoriteAsync(record, cancellationToken)
            .ConfigureAwait(false);
        var dto = FavoriteDto.FromRecord(result.Record);
        if (result.Conflict)
        {
            return StatusCode(StatusCodes.Status409Conflict, dto);
        }

        return Ok(dto);
    }

    /// <summary>
    /// Creates or updates favorite state for up to 100 items in one request.
    /// Conflicts are reported per item without discarding valid changes.
    /// </summary>
    /// <param name="request">Batch favorite payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Per-item outcomes and applied/conflict counts.</returns>
    [HttpPut("batch")]
    public async Task<ActionResult<FavoriteBatchResponse>> PutBatch(
        [FromBody] FavoriteBatchRequest? request,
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

        var validationError = FavoriteValidator.ValidateBatch(request);
        if (validationError is not null)
        {
            return BadRequestError(validationError);
        }

        var accessCache = new Dictionary<Guid, bool>();
        var records = new List<FavoriteRecord>(request!.Changes.Count);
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
            ? Array.Empty<FavoriteWriteResult>()
            : await _store.UpsertFavoriteBatchAsync(records, cancellationToken)
                .ConfigureAwait(false);

        var results = new List<FavoriteBatchResult>(writeResults.Count);
        var conflicts = 0;
        foreach (var writeResult in writeResults)
        {
            if (writeResult.Conflict)
            {
                conflicts++;
            }

            results.Add(new FavoriteBatchResult
            {
                ItemId = writeResult.Record.ItemId,
                Conflict = writeResult.Conflict,
                Favorite = FavoriteDto.FromRecord(writeResult.Record)
            });
        }

        return Ok(new FavoriteBatchResponse
        {
            Applied = writeResults.Count - conflicts,
            Conflicts = conflicts,
            Results = results
        });
    }

    private static FavoriteRecord ToRecord(
        Guid userId,
        string normalizedItemId,
        FavoriteUpdateRequest request) => new()
    {
        UserId = userId,
        ItemId = normalizedItemId,
        IsFavorite = request.IsFavorite,
        DeviceId = request.DeviceId?.Trim() ?? string.Empty,
        UpdatedAt = request.UpdatedAt is null
            ? default
            : EnsureUtc(request.UpdatedAt.Value)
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
        _libraryManager.GetItemById<BaseItem>(itemId, userId) is not null;

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
