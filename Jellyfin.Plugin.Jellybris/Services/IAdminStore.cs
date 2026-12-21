using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Administrative database diagnostics, backup and restore operations.
/// </summary>
public interface IAdminStore
{
    /// <summary>
    /// Collects database size, schema version, integrity and row counts.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Database diagnostics.</returns>
    Task<AdminDatabaseDiagnosticsDto> GetDatabaseDiagnosticsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a consistent SQLite backup file at <paramref name="destinationPath"/>.
    /// </summary>
    /// <param name="destinationPath">Destination SQLite file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the backup is written.</returns>
    Task CreateBackupAsync(string destinationPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs SQLite's integrity check on the live database.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when SQLite reports <c>ok</c>.</returns>
    Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates and restores a SQLite backup file into the live database.
    /// </summary>
    /// <param name="sourcePath">Backup SQLite file path to restore.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the restore is applied.</returns>
    Task RestoreBackupAsync(string sourcePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets data counts for one user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Per-module counts for that user.</returns>
    Task<AdminUserCountsDto> GetUserDataCountsAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets data counts grouped by user for every user present in the database.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Counts keyed by Jellyfin user identifier.</returns>
    Task<IReadOnlyDictionary<Guid, AdminUserCountsDto>> GetAllUserDataCountsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every annotation owned by a user, including tombstones.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="includeDeleted">Whether tombstones are included.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Annotations owned by the user.</returns>
    Task<IReadOnlyList<AnnotationRecord>> ListUserAnnotationsAsync(
        Guid userId,
        bool includeDeleted = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every reading progress record owned by a user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Progress rows owned by the user.</returns>
    Task<IReadOnlyList<ReadingProgressRecord>> ListUserProgressAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every client data blob owned by a user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Blob rows owned by the user.</returns>
    Task<IReadOnlyList<ClientDataBlobRecord>> ListUserBlobsAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every reading session owned by a user.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Session rows owned by the user.</returns>
    Task<IReadOnlyList<ReadingSessionRecord>> ListUserSessionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists every favorite record owned by a user, including tombstones.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Favorite rows owned by the user.</returns>
    Task<IReadOnlyList<FavoriteRecord>> ListUserFavoritesAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes data for one user and module.
    /// </summary>
    /// <param name="userId">Jellyfin user identifier.</param>
    /// <param name="module">Module name: annotations, progress, blobs, sessions, favorites or all.</param>
    /// <param name="itemId">Optional library item/reserved blob identifier filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of deleted rows.</returns>
    Task<int> DeleteUserDataAsync(
        Guid userId,
        string module,
        string? itemId = null,
        CancellationToken cancellationToken = default);
}
