using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Per-user synchronization reset marker used by clients to detect full wipes.
/// </summary>
public interface ISyncStateStore
{
    /// <summary>
    /// Gets the current synchronization state for a user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The user's data epoch and last wipe timestamp.</returns>
    Task<UserSyncStateDto> GetSyncStateAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}
