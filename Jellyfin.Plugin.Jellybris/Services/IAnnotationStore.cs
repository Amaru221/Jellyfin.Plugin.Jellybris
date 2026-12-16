using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Persistent storage contract for user annotations.
/// </summary>
public interface IAnnotationStore
{
    /// <summary>
    /// Creates the database schema/migrations if needed (idempotent).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the store is ready.</returns>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets one annotation by owner and identifier.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="id">Annotation identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The annotation or null when not found for that user.</returns>
    Task<AnnotationRecord?> GetByIdAsync(Guid userId, string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists annotations for a user, optionally filtered by item.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="itemId">Optional library item identifier.</param>
    /// <param name="includeDeleted">Whether tombstones are included.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching annotations ordered by creation time and id.</returns>
    Task<IReadOnlyList<AnnotationRecord>> ListAsync(
        Guid userId,
        string? itemId = null,
        bool includeDeleted = false,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates or updates one annotation, assigning server timestamps and revision.
    /// </summary>
    /// <param name="annotation">Annotation to persist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored annotation with server metadata.</returns>
    Task<AnnotationRecord> UpsertAsync(AnnotationRecord annotation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically creates or updates a batch of annotations for one user.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="annotations">Annotations to persist.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The stored annotations in input order.</returns>
    Task<IReadOnlyList<AnnotationRecord>> UpsertManyAsync(
        Guid userId,
        IEnumerable<AnnotationRecord> annotations,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks an annotation as a tombstone.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="id">Annotation identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The tombstone, or null when the annotation does not exist for that user.</returns>
    Task<AnnotationRecord?> SoftDeleteAsync(Guid userId, string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns annotations updated strictly after <paramref name="since"/>, including tombstones.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="since">Optional UTC cursor; null returns every annotation of the user.</param>
    /// <param name="itemId">Optional library item filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Changed annotations ordered by update time and revision.</returns>
    Task<IReadOnlyList<AnnotationRecord>> GetChangesSinceAsync(
        Guid userId,
        DateTime? since,
        string? itemId = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a consistent backup copy of the database.
    /// </summary>
    /// <param name="destinationPath">Destination SQLite file path.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the backup is written.</returns>
    Task CreateBackupAsync(string destinationPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs SQLite's integrity check on the database.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>True when SQLite reports <c>ok</c>.</returns>
    Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default);
}
