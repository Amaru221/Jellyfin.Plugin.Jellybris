using System.Security.Claims;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.Jellybris.Controllers;

/// <summary>
/// Authenticated read-only REST API for per-user reading statistics.
/// </summary>
[ApiController]
[Authorize]
[Route("Jellybris/Statistics")]
public sealed class StatisticsController : ControllerBase
{
    private const string UserIdClaimType = "Jellyfin-UserId";

    private readonly ReadingStatisticsService _statisticsService;
    private readonly PluginConfigurationStore _configuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatisticsController"/> class.
    /// </summary>
    /// <param name="statisticsService">Reading statistics service.</param>
    /// <param name="configurationStore">Optional plugin configuration store (defaults to live config).</param>
    public StatisticsController(
        ReadingStatisticsService statisticsService,
        PluginConfigurationStore? configurationStore = null)
    {
        _statisticsService = statisticsService;
        _configuration = configurationStore ?? new PluginConfigurationStore();
    }

    /// <summary>
    /// Gets the authenticated user's reading statistics computed from their
    /// sessions and reading progress.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's reading statistics.</returns>
    [HttpGet]
    public async Task<ActionResult<ReadingStatisticsDto>> Get(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetAuthenticatedUserId(out var userId))
        {
            return Unauthorized();
        }

        if (!_configuration.GetConfiguration().StatisticsEnabled)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new ApiErrorResponse
                {
                    Code = "module_disabled",
                    Message = "Jellybris statistics module is disabled in the plugin configuration."
                });
        }

        var statistics = await _statisticsService.GetStatisticsAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        return Ok(statistics);
    }

    private bool TryGetAuthenticatedUserId(out Guid userId)
    {
        var principal = HttpContext?.User;
        var claim = principal?.FindFirst(UserIdClaimType) ?? principal?.FindFirst(ClaimTypes.NameIdentifier);
        return Guid.TryParse(claim?.Value, out userId) && userId != Guid.Empty;
    }
}
