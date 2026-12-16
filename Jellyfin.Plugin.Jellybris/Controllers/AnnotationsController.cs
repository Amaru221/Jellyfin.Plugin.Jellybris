using System.Security.Claims;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellybris.Controllers;

/// <summary>
/// Authenticated REST API for per-user annotation synchronization.
/// The user identifier always comes from the authenticated Jellyfin token and
/// item access is validated against Jellyfin's library manager.
/// </summary>
[ApiController]
[Authorize]
[Route("Jellybris/Annotations")]
public sealed class AnnotationsController : ControllerBase
{
    private const string UserIdClaimType = "Jellyfin-UserId";

    private readonly IAnnotationStore _store;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<AnnotationsController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnnotationsController"/> class.
    /// </summary>
    /// <param name="store">Persistent annotation store.</param>
    /// <param name="libraryManager">Jellyfin library manager used for item access checks.</param>
    /// <param name="logger">Logger.</param>
    public AnnotationsController(
        IAnnotationStore store,
        ILibraryManager libraryManager,
        ILogger<AnnotationsController> logger)
    {
        _store = store;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>
    /// Lists the authenticated user's annotations, optionally filtered by item.
    /// </summary>
    /// <param name="itemId">Jellyfin library item identifier.</param>
    /// <param name="includeDeleted">Whether tombstones are included.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The matching annotations.</returns>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AnnotationDto>>> List(
        [FromQuery] string? itemId,
        [FromQuery] bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        if (!TryParseItemId(itemId, out var itemGuid))
        {
            return BadRequest("itemId is required and must be a valid GUID.");
        }

        if (!CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var records = await _store.ListAsync(userId, itemId!.Trim(), includeDeleted, cancellationToken)
            .ConfigureAwait(false);
        return Ok(records.Select(AnnotationDto.FromRecord).ToList());
    }

    /// <summary>
    /// Creates or updates an annotation for the authenticated user.
    /// </summary>
    /// <param name="request">Annotation payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored annotation with server metadata.</returns>
    [HttpPost]
    public async Task<ActionResult<AnnotationDto>> Upsert(
        [FromBody] AnnotationUpsertRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        if (!CanAccessItem(userId, Guid.Parse(request!.ItemId.Trim())))
        {
            return Forbid();
        }

        var saved = await _store.UpsertAsync(ToRecord(userId, request), cancellationToken)
            .ConfigureAwait(false);
        return Ok(AnnotationDto.FromRecord(saved));
    }

    /// <summary>
    /// Updates an existing annotation owned by the authenticated user.
    /// </summary>
    /// <param name="id">Annotation identifier.</param>
    /// <param name="request">Annotation payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated annotation.</returns>
    [HttpPut("{id}")]
    public async Task<ActionResult<AnnotationDto>> Update(
        [FromRoute] string id,
        [FromBody] AnnotationUpsertRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            return BadRequest("id is required.");
        }

        var validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        if (!string.Equals(id.Trim(), request!.Id.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("Route id and body id must match.");
        }

        var existing = await _store.GetByIdAsync(userId, id.Trim(), cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return NotFound();
        }

        if (!string.Equals(existing.ItemId, request.ItemId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest("itemId cannot be changed on an existing annotation.");
        }

        if (!TryParseItemId(existing.ItemId, out var itemGuid) || !CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var record = ToRecord(userId, request) with
        {
            Id = id.Trim(),
            ItemId = existing.ItemId,
            CreatedAt = existing.CreatedAt
        };
        var saved = await _store.UpsertAsync(record, cancellationToken).ConfigureAwait(false);
        return Ok(AnnotationDto.FromRecord(saved));
    }

    /// <summary>
    /// Soft-deletes an annotation owned by the authenticated user (tombstone).
    /// </summary>
    /// <param name="id">Annotation identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The tombstone with server metadata.</returns>
    [HttpDelete("{id}")]
    public async Task<ActionResult<AnnotationDto>> Delete(
        [FromRoute] string id,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            return BadRequest("id is required.");
        }

        var existing = await _store.GetByIdAsync(userId, id.Trim(), cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return NotFound();
        }

        if (!TryParseItemId(existing.ItemId, out var itemGuid) || !CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var deleted = await _store.SoftDeleteAsync(userId, id.Trim(), cancellationToken).ConfigureAwait(false);
        return deleted is null ? NotFound() : Ok(AnnotationDto.FromRecord(deleted));
    }

    /// <summary>
    /// Applies a batch of client changes and returns the user's annotations
    /// updated after <c>since</c> (including tombstones).
    /// </summary>
    /// <param name="request">Sync request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The applied count, server cursor and changed annotations.</returns>
    [HttpPost("Sync")]
    public async Task<ActionResult<SyncResponse>> Sync(
        [FromBody] SyncRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        if (request is null)
        {
            return BadRequest("Request body is required.");
        }

        string? filterItemId = null;
        if (request.ItemId is not null)
        {
            if (!TryParseItemId(request.ItemId, out var filterItemGuid) || !CanAccessItem(userId, filterItemGuid))
            {
                return Forbid();
            }

            filterItemId = request.ItemId.Trim();
        }

        var accessCache = new Dictionary<Guid, bool>();
        var records = new List<AnnotationRecord>(request.Changes?.Count ?? 0);
        if (request.Changes is not null)
        {
            foreach (var change in request.Changes)
            {
                var validationError = ValidateRequest(change);
                if (validationError is not null)
                {
                    return validationError;
                }

                var itemGuid = Guid.Parse(change!.ItemId.Trim());
                if (!accessCache.TryGetValue(itemGuid, out var canAccess))
                {
                    canAccess = CanAccessItem(userId, itemGuid);
                    accessCache[itemGuid] = canAccess;
                }

                if (!canAccess)
                {
                    return Forbid();
                }

                records.Add(ToRecord(userId, change));
            }
        }

        if (records.Count > 0)
        {
            await _store.UpsertManyAsync(userId, records, cancellationToken).ConfigureAwait(false);
        }

        var serverTime = DateTime.UtcNow;
        var changed = await _store.GetChangesSinceAsync(userId, request.Since, filterItemId, cancellationToken)
            .ConfigureAwait(false);
        _logger.LogDebug(
            "Jellybris sync for user {UserId} applied {Applied} changes and returned {Returned} annotations.",
            userId,
            records.Count,
            changed.Count);

        return Ok(new SyncResponse
        {
            ServerTime = serverTime,
            Applied = records.Count,
            Annotations = changed.Select(AnnotationDto.FromRecord).ToList()
        });
    }

    private static ActionResult? ValidateRequest(AnnotationUpsertRequest? request)
    {
        if (request is null)
        {
            return new BadRequestObjectResult("Request body is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Id))
        {
            return new BadRequestObjectResult("id is required.");
        }

        if (!TryParseItemId(request.ItemId, out _))
        {
            return new BadRequestObjectResult("itemId is required and must be a valid GUID.");
        }

        if (string.IsNullOrWhiteSpace(request.Format))
        {
            return new BadRequestObjectResult("format is required.");
        }

        if (request.Page < 0)
        {
            return new BadRequestObjectResult("page must be zero or greater.");
        }

        if (!Enum.IsDefined(request.Kind))
        {
            return new BadRequestObjectResult("kind is not supported.");
        }

        return null;
    }

    private static bool TryParseItemId(string? itemId, out Guid itemGuid) =>
        Guid.TryParse(itemId?.Trim(), out itemGuid) && itemGuid != Guid.Empty;

    private static AnnotationRecord ToRecord(Guid userId, AnnotationUpsertRequest request) => new()
    {
        Id = request.Id.Trim(),
        UserId = userId,
        ItemId = request.ItemId.Trim(),
        Kind = request.Kind,
        Format = request.Format.Trim(),
        CfiStart = request.CfiStart ?? string.Empty,
        CfiEnd = request.CfiEnd ?? string.Empty,
        Page = request.Page,
        Rects = request.Rects is null ? Array.Empty<double>() : request.Rects.ToList(),
        SelectedText = request.SelectedText ?? string.Empty,
        Note = request.Note ?? string.Empty,
        Color = request.Color,
        CreatedAt = request.CreatedAt ?? default,
        DeletedAt = request.DeletedAt
    };

    private bool TryGetAuthenticatedUserId(out Guid userId)
    {
        var principal = HttpContext?.User;
        var claim = principal?.FindFirst(UserIdClaimType) ?? principal?.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim?.Value, out userId) && userId != Guid.Empty;
    }

    private bool CanAccessItem(Guid userId, Guid itemId) =>
        _libraryManager.GetItemById<BaseItem>(itemId, userId) is not null;
}
