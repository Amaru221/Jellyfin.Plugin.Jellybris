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
/// Authenticated REST API for reading session lifecycle
/// (<c>start</c>, <c>heartbeat</c> and <c>end</c>).
/// </summary>
[ApiController]
[Authorize]
[Route("Jellybris/Sessions")]
public sealed class SessionsController : ControllerBase
{
    private const string UserIdClaimType = "Jellyfin-UserId";

    private readonly IReadingSessionStore _store;
    private readonly ILibraryManager _libraryManager;
    private readonly PluginConfigurationStore _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="SessionsController"/> class.
    /// </summary>
    /// <param name="store">Persistent reading session store.</param>
    /// <param name="libraryManager">Jellyfin library manager used for item access checks.</param>
    /// <param name="configurationStore">Optional plugin configuration store (defaults to live config).</param>
    public SessionsController(
        IReadingSessionStore store,
        ILibraryManager libraryManager,
        PluginConfigurationStore? configurationStore = null)
    {
        _store = store;
        _libraryManager = libraryManager;
        _configuration = configurationStore ?? new PluginConfigurationStore();
    }

    private ObjectResult? ModuleDisabled()
    {
        if (_configuration.GetConfiguration().ReadingSessionsEnabled)
        {
            return null;
        }

        return StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new ApiErrorResponse
            {
                Code = "module_disabled",
                Message = "Jellybris reading sessions module is disabled in the plugin configuration."
            });
    }

    /// <summary>
    /// Starts a new active reading session for the authenticated user.
    /// </summary>
    /// <param name="request">Start session payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The created active session.</returns>
    [HttpPost("start")]
    public async Task<ActionResult<ReadingSessionDto>> Start(
        [FromBody] StartReadingSessionRequest? request,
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

        var validationError = ReadingSessionValidator.ValidateStart(request);
        if (validationError is not null)
        {
            return BadRequestError(validationError);
        }

        var itemGuid = Guid.Parse(request!.ItemId.Trim());
        if (!CanAccessItem(userId, itemGuid))
        {
            return Forbid();
        }

        var session = await _store.StartSessionAsync(
            userId,
            AnnotationValidator.NormalizeGuid(request.ItemId),
            request.DeviceId?.Trim() ?? string.Empty,
            cancellationToken).ConfigureAwait(false);
        return Ok(ReadingSessionDto.FromRecord(session));
    }

    /// <summary>
    /// Records a heartbeat for an active session owned by the authenticated
    /// user. Returns 409 Conflict with the current session when it is already
    /// closed.
    /// </summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The updated session, 409 with the closed session, or an error.</returns>
    [HttpPost("{sessionId}/heartbeat")]
    public async Task<ActionResult<ReadingSessionDto>> Heartbeat(
        [FromRoute] string sessionId,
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

        if (!TryParseSessionId(sessionId, out var sessionGuid))
        {
            return BadRequestError("sessionId must be a valid GUID.");
        }

        var existing = await _store.GetSessionAsync(userId, sessionGuid, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            return NotFoundError();
        }

        if (!CanAccessItem(userId, Guid.Parse(existing.ItemId)))
        {
            return Forbid();
        }

        var result = await _store.HeartbeatSessionAsync(userId, sessionGuid, cancellationToken)
            .ConfigureAwait(false);
        if (result.Outcome == ReadingSessionUpdateOutcome.NotFound || result.Record is null)
        {
            return NotFoundError();
        }

        var dto = ReadingSessionDto.FromRecord(result.Record);
        if (result.Outcome == ReadingSessionUpdateOutcome.AlreadyClosed)
        {
            return StatusCode(StatusCodes.Status409Conflict, dto);
        }

        return Ok(dto);
    }

    /// <summary>
    /// Ends a session owned by the authenticated user. Ending an already
    /// closed session is idempotent and returns the current session.
    /// </summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The ended session, or an error.</returns>
    [HttpPost("{sessionId}/end")]
    public async Task<ActionResult<ReadingSessionDto>> End(
        [FromRoute] string sessionId,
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

        if (!TryParseSessionId(sessionId, out var sessionGuid))
        {
            return BadRequestError("sessionId must be a valid GUID.");
        }

        var existing = await _store.GetSessionAsync(userId, sessionGuid, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            return NotFoundError();
        }

        if (!CanAccessItem(userId, Guid.Parse(existing.ItemId)))
        {
            return Forbid();
        }

        var result = await _store.EndSessionAsync(userId, sessionGuid, cancellationToken)
            .ConfigureAwait(false);
        if (result.Outcome == ReadingSessionUpdateOutcome.NotFound || result.Record is null)
        {
            return NotFoundError();
        }

        return Ok(ReadingSessionDto.FromRecord(result.Record));
    }

    private static bool TryParseSessionId(string? sessionId, out Guid sessionGuid) =>
        Guid.TryParse(sessionId?.Trim(), out sessionGuid) && sessionGuid != Guid.Empty;

    private BadRequestObjectResult BadRequestError(string message) =>
        BadRequest(new ApiErrorResponse
        {
            Code = "validation_error",
            Message = message
        });

    private NotFoundObjectResult NotFoundError() =>
        NotFound(new ApiErrorResponse
        {
            Code = "not_found",
            Message = "Reading session not found."
        });

    private bool TryGetAuthenticatedUserId(out Guid userId)
    {
        var principal = HttpContext?.User;
        var claim = principal?.FindFirst(UserIdClaimType) ?? principal?.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim?.Value, out userId) && userId != Guid.Empty;
    }

    private bool CanAccessItem(Guid userId, Guid itemId) =>
        _libraryManager.GetItemById<BaseItem>(itemId, userId) is not null;
}
