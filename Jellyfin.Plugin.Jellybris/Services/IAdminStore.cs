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
}
