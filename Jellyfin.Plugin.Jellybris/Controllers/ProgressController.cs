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
    private readonly PluginConfigurationStore _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProgressController"/> class.
    /// </summary>
    /// <param name="store">Persistent reading progress store.</param>
    /// <param name="libraryManager">Jellyfin library manager used for item access checks.</param>
    /// <param name="configurationStore">Optional plugin configuration store (defaults to live config).</param>
    public ProgressController(
        IReadingProgressStore store,
        ILibraryManager libraryManager,
        PluginConfigurationStore? configurationStore = null)
    {
        _store = store;
        _libraryManager = libraryManager;
        _configuration = configurationStore ?? new PluginConfigurationStore();
    }

    private ObjectResult? ModuleDisabled()
    {
        if (_configuration.GetConfiguration().ReadingProgressEnabled)
        {
            return null;
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new ApiErrorResponse
            {
                Code = "module_disabled",
                Message = "Jellybris reading progress module is disabled in the plugin configuration."
            });
    }

    /// <summary>
    /// Gets every stored reading progress record for the authenticated user so
    /// clients can build a synchronized "Continue reading" shelf.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's progress records ordered newest first.</returns>
    [HttpGet]
    public async Task<ActionResult<ReadingProgressListResponse>> List(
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

        var records = await _store.ListProgressAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(new ReadingProgressListResponse
        {
            Items = records.Select(ReadingProgressDto.FromRecord).ToArray()
        });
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

        var disabled = ModuleDisabled();
        if (disabled is not null)
        {
            return disabled;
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

        var record = ToRecord(userId, AnnotationValidator.NormalizeGuid(itemId), request!);
        var result = await _store.UpsertProgressAsync(record, cancellationToken).ConfigureAwait(false);
        var dto = ReadingProgressDto.FromRecord(result.Record);
        if (result.Conflict)
        {
            return StatusCode(StatusCodes.Status409Conflict, dto);
        }

        return Ok(dto);
    }

    /// <summary>
    /// Creates or updates reading progress for up to 100 items in one request.
    /// The batch is validated and access-checked as a whole; per-item stale
    /// <c>lastReadAt</c> conflicts are reported in the response without
    /// discarding the valid changes in the same batch.
    /// </summary>
    /// <param name="request">Batch progress payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Per-item outcomes and applied/conflict counts.</returns>
    [HttpPut("batch")]
    public async Task<ActionResult<ReadingProgressBatchResponse>> PutBatch(
        [FromBody] ReadingProgressBatchRequest? request,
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
        var validationError = ReadingProgressValidator.ValidateBatch(
            request,
            configuration.GetEffectiveMaxProgressBatchSize());
        if (validationError is not null)
        {
            return BadRequestError(validationError);
        }

        var accessCache = new Dictionary<Guid, bool>();
        var records = new List<ReadingProgressRecord>(request!.Changes.Count);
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
            ? Array.Empty<ReadingProgressWriteResult>()
            : await _store.UpsertProgressBatchAsync(records, cancellationToken).ConfigureAwait(false);

        var results = new List<ReadingProgressBatchResult>(writeResults.Count);
        var conflicts = 0;
        foreach (var writeResult in writeResults)
        {
            if (writeResult.Conflict)
            {
                conflicts++;
            }

            results.Add(new ReadingProgressBatchResult
            {
                ItemId = writeResult.Record.ItemId,
                Conflict = writeResult.Conflict,
                Progress = ReadingProgressDto.FromRecord(writeResult.Record)
            });
        }

        return Ok(new ReadingProgressBatchResponse
        {
            Applied = writeResults.Count - conflicts,
            Conflicts = conflicts,
            Results = results
        });
    }

    private static ReadingProgressRecord ToRecord(
        Guid userId,
        string normalizedItemId,
        ReadingProgressUpdateRequest request) => new()
    {
        UserId = userId,
        ItemId = normalizedItemId,
        Percentage = request.Percentage,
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

