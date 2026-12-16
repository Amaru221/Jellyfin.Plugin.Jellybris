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
/// Authenticated REST API for per-user reading progress synchronization across
/// the universal, page and chapter tiers.
/// </summary>
[ApiController]
[Authorize]
[Route("Jellybris/Progress")]
public sealed class ProgressController : ControllerBase
{
    private const string UserIdClaimType = "Jellyfin-UserId";

    private readonly IReadingProgressStore _store;
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProgressController"/> class.
    /// </summary>
    /// <param name="store">Persistent reading progress store.</param>
    /// <param name="libraryManager">Jellyfin library manager used for item access checks.</param>
    public ProgressController(
        IReadingProgressStore store,
        ILibraryManager libraryManager)
    {
        _store = store;
        _libraryManager = libraryManager;
    }

    /// <summary>
    /// Gets the authenticated user's reading progress for one library item.
    /// </summary>
    /// <param name="itemId">Jellyfin library item identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored progress, 404 when absent, or 403 without item access.</returns>
    [HttpGet("{itemId}")]
    public async Task<ActionResult<ReadingProgressDto>> Get(
        [FromRoute] string itemId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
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
        var progress = await _store.GetProgressAsync(userId, normalizedItemId, cancellationToken)
            .ConfigureAwait(false);
        if (progress is null)
        {
            return NotFound(new ApiErrorResponse
            {
                Code = "not_found",
                Message = "Reading progress not found."
            });
        }

        return Ok(ReadingProgressDto.FromRecord(progress));
    }

    /// <summary>
    /// Creates or updates the authenticated user's reading progress for one item.
    /// Returns 409 Conflict with the current server state when the supplied
    /// <c>lastReadAt</c> is older than the stored one.
    /// </summary>
    /// <param name="itemId">Jellyfin library item identifier.</param>
    /// <param name="request">Progress payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The saved progress, 409 with current server progress, or an error.</returns>
    [HttpPut("{itemId}")]
    public async Task<ActionResult<ReadingProgressDto>> Put(
        [FromRoute] string itemId,
        [FromBody] ReadingProgressUpdateRequest? request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        if (!TryParseItemId(itemId, out var itemGuid))
        {
            return BadRequestError("itemId must be a valid GUID.");
        }

        var validationError = ReadingProgressValidator.Validate(request);
        if (validationError is not null)
        {
            return BadRequestError(validationError);
        }

        if (!CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var record = new ReadingProgressRecord
        {
            UserId = userId,
            ItemId = AnnotationValidator.NormalizeGuid(itemId),
            Percentage = request!.Percentage,
            Position = request.Position?.Trim() ?? string.Empty,
            IsFinished = request.IsFinished,
            CurrentPage = request.CurrentPage,
            TotalPages = request.TotalPages,
            ChapterIndex = request.ChapterIndex,
            ChapterTitle = request.ChapterTitle?.Trim() ?? string.Empty,
            PageInChapter = request.PageInChapter,
            TotalPagesInChapter = request.TotalPagesInChapter,
            DeviceId = request.DeviceId?.Trim() ?? string.Empty,
            LastReadAt = request.LastReadAt is null
                ? default
                : EnsureUtc(request.LastReadAt.Value)
        };

        var result = await _store.UpsertProgressAsync(record, cancellationToken).ConfigureAwait(false);
        var dto = ReadingProgressDto.FromRecord(result.Record);
        if (result.Conflict)
        {
            return StatusCode(StatusCodes.Status409Conflict, dto);
        }

        return Ok(dto);
    }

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

