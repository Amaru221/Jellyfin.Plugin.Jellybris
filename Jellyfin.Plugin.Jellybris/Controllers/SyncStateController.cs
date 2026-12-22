using System.Security.Claims;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Jellybris.Controllers;

/// <summary>
/// Authenticated endpoint exposing the per-user data epoch so clients can
/// detect administrator wipes and offer to clear local data.
/// </summary>
[ApiController]
[Authorize]
[Route("Jellybris/SyncState")]
public sealed class SyncStateController : ControllerBase
{
    private const string UserIdClaimType = "Jellyfin-UserId";

    private readonly ISyncStateStore _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="SyncStateController"/> class.
    /// </summary>
    /// <param name="store">Synchronization state store.</param>
    public SyncStateController(ISyncStateStore store)
    {
        _store = store;
    }

    /// <summary>
    /// Gets the authenticated user's current data epoch and last wipe time.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's synchronization state.</returns>
    [HttpGet]
    public async Task<ActionResult<UserSyncStateDto>> Get(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        var state = await _store.GetSyncStateAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(state);
    }

    private bool TryGetAuthenticatedUserId(out Guid userId)
    {
        var principal = HttpContext?.User;
        var claim = principal?.FindFirst(UserIdClaimType) ?? principal?.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim?.Value, out userId) && userId != Guid.Empty;
    }
}
