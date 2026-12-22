using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.Jellybris.Models;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// SQLite-backed annotation store with versioned migrations, per-user isolation
/// and online backups.
/// </summary>
public sealed class SqliteAnnotationStore :
    IAnnotationStore,
    IReadingProgressStore,
    IClientDataBlobStore,
    IReadingSessionStore,
    IFavoriteStore,
    IAdminStore,
    ISyncStateStore
{
    /// <summary>
    /// Current schema version stored in SQLite's <c>user_version</c> pragma.
    /// Version 1: Annotations; version 2: ReadingProgress; version 3:
    /// ClientDataBlobs; version 4: ReadingSessions; version 5: Favorites;
    /// version 6: SyncState.
    /// </summary>
    public const int CurrentSchemaVersion = 6;

    private const string SelectColumns = """
        Id, UserId, ItemId, Kind, Format, CfiStart, CfiEnd, Page,
        Rects, SelectedText, Note, Color, CreatedAt, UpdatedAt, DeletedAt, Revision
        """;

    private const string ProgressSelectColumns = """
        UserId, ItemId, Percentage, Position, IsFinished, CurrentPage, TotalPages,
        ChapterIndex, ChapterTitle, PageInChapter, TotalPagesInChapter, DeviceId,
        LastReadAt, UpdatedAt, Revision
        """;

    private const string BlobSelectColumns = """
        UserId, ItemId, Data, DeviceId, UpdatedAt, ServerUpdatedAt, Revision
        """;

    private const string SessionSelectColumns = """
        Id, UserId, ItemId, DeviceId, StartedAt, LastActivityAt, EndedAt,
        DurationSeconds, Status
        """;

    private const string FavoriteSelectColumns = """
        UserId, ItemId, IsFavorite, DeviceId, UpdatedAt, ServerUpdatedAt, Revision
        """;

    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE IF NOT EXISTS Annotations (
            Id TEXT NOT NULL,
            UserId TEXT NOT NULL,
            ItemId TEXT NOT NULL,
            Kind TEXT NOT NULL,
            Format TEXT NOT NULL,
            CfiStart TEXT NOT NULL DEFAULT '',
            CfiEnd TEXT NOT NULL DEFAULT '',
            Page INTEGER NOT NULL DEFAULT 0,
            Rects TEXT NOT NULL DEFAULT '[]',
            SelectedText TEXT NOT NULL DEFAULT '',
            Note TEXT NOT NULL DEFAULT '',
            Color INTEGER NOT NULL,
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL,
            DeletedAt TEXT,
            Revision INTEGER NOT NULL,
            PRIMARY KEY (UserId, Id)
        );

        CREATE INDEX IF NOT EXISTS IX_Annotations_UserId_ItemId
            ON Annotations (UserId, ItemId);

        CREATE INDEX IF NOT EXISTS IX_Annotations_UserId_UpdatedAt
            ON Annotations (UserId, UpdatedAt);

        CREATE INDEX IF NOT EXISTS IX_Annotations_UpdatedAt
            ON Annotations (UpdatedAt);
        """,
        """
        CREATE TABLE IF NOT EXISTS ReadingProgress (
            UserId TEXT NOT NULL,
            ItemId TEXT NOT NULL,
            Percentage REAL NOT NULL DEFAULT 0,
            Position TEXT NOT NULL DEFAULT '',
            IsFinished INTEGER NOT NULL DEFAULT 0,
            CurrentPage INTEGER NOT NULL DEFAULT 0,
            TotalPages INTEGER NOT NULL DEFAULT 0,
            ChapterIndex INTEGER NOT NULL DEFAULT 0,
            ChapterTitle TEXT NOT NULL DEFAULT '',
            PageInChapter INTEGER NOT NULL DEFAULT 0,
            TotalPagesInChapter INTEGER NOT NULL DEFAULT 0,
            DeviceId TEXT NOT NULL DEFAULT '',
            LastReadAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL,
            Revision INTEGER NOT NULL,
            PRIMARY KEY (UserId, ItemId)
        );

        CREATE INDEX IF NOT EXISTS IX_ReadingProgress_UserId_ItemId
            ON ReadingProgress (UserId, ItemId);

        CREATE INDEX IF NOT EXISTS IX_ReadingProgress_UserId_UpdatedAt
            ON ReadingProgress (UserId, UpdatedAt);

        CREATE INDEX IF NOT EXISTS IX_ReadingProgress_UpdatedAt
            ON ReadingProgress (UpdatedAt);
        """,
        """
        CREATE TABLE IF NOT EXISTS ClientDataBlobs (
            UserId TEXT NOT NULL,
            ItemId TEXT NOT NULL,
            Data TEXT NOT NULL,
            DeviceId TEXT NOT NULL DEFAULT '',
            UpdatedAt TEXT NOT NULL,
            ServerUpdatedAt TEXT NOT NULL,
            Revision INTEGER NOT NULL,
            PRIMARY KEY (UserId, ItemId)
        );

        CREATE INDEX IF NOT EXISTS IX_ClientDataBlobs_UserId_ItemId
            ON ClientDataBlobs (UserId, ItemId);

        CREATE INDEX IF NOT EXISTS IX_ClientDataBlobs_UserId_UpdatedAt
            ON ClientDataBlobs (UserId, UpdatedAt);

        CREATE INDEX IF NOT EXISTS IX_ClientDataBlobs_UpdatedAt
            ON ClientDataBlobs (UpdatedAt);
        """,
        """
        CREATE TABLE IF NOT EXISTS ReadingSessions (
            Id TEXT NOT NULL,
            UserId TEXT NOT NULL,
            ItemId TEXT NOT NULL,
            DeviceId TEXT NOT NULL DEFAULT '',
            StartedAt TEXT NOT NULL,
            LastActivityAt TEXT NOT NULL,
            EndedAt TEXT NULL,
            DurationSeconds INTEGER NOT NULL DEFAULT 0,
            Status TEXT NOT NULL,
            PRIMARY KEY (UserId, Id)
        );

        CREATE INDEX IF NOT EXISTS IX_ReadingSessions_UserId_ItemId
            ON ReadingSessions (UserId, ItemId);

        CREATE INDEX IF NOT EXISTS IX_ReadingSessions_UserId_StartedAt
            ON ReadingSessions (UserId, StartedAt);

        CREATE INDEX IF NOT EXISTS IX_ReadingSessions_Status_LastActivityAt
            ON ReadingSessions (Status, LastActivityAt);
        """,
        """
        CREATE TABLE IF NOT EXISTS Favorites (
            UserId TEXT NOT NULL,
            ItemId TEXT NOT NULL,
            IsFavorite INTEGER NOT NULL DEFAULT 0,
            DeviceId TEXT NOT NULL DEFAULT '',
            UpdatedAt TEXT NOT NULL,
            ServerUpdatedAt TEXT NOT NULL,
            Revision INTEGER NOT NULL,
            PRIMARY KEY (UserId, ItemId)
        );

        CREATE INDEX IF NOT EXISTS IX_Favorites_UserId_UpdatedAt
            ON Favorites (UserId, UpdatedAt);

        CREATE INDEX IF NOT EXISTS IX_Favorites_UpdatedAt
            ON Favorites (UpdatedAt);
        """,
        """
        CREATE TABLE IF NOT EXISTS SyncState (
            UserId TEXT NOT NULL PRIMARY KEY,
            DataEpoch INTEGER NOT NULL DEFAULT 0,
            WipedAt TEXT NULL
        );
        """
    ];

    private readonly string _databasePath;
    private readonly string _connectionString;
    private readonly Func<DateTime> _clock;
    private readonly SemaphoreSlim _initializeLock = new(1, 1);
    private volatile bool _initialized;

    /// <summary>
    /// Initializes a new instance of the <see cref="SqliteAnnotationStore"/> class.
    /// </summary>
    /// <param name="databasePath">Path to the SQLite database file.</param>
    /// <param name="clock">Optional UTC clock (used by tests).</param>
    public SqliteAnnotationStore(string databasePath, Func<DateTime>? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        _databasePath = Path.GetFullPath(databasePath);
        _clock = clock ?? (() => DateTime.UtcNow);

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true
        };
        _connectionString = builder.ToString();
    }

    /// <summary>
    /// Gets the full path to the SQLite database file.
    /// </summary>
    public string DatabasePath => _databasePath;

    /// <summary>
    /// Gets the default database path under Jellyfin's plugin data directory.
    /// </summary>
    /// <param name="jellyfinDataPath">Jellyfin <c>DataPath</c> value.</param>
    /// <returns>Full path to <c>Jellybris/annotations.db</c>.</returns>
    public static string GetDefaultDatabasePath(string jellyfinDataPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jellyfinDataPath);
        return Path.Combine(jellyfinDataPath, "Jellybris", "annotations.db");
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        await _initializeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
            {
                return;
            }

            var directory = Path.GetDirectoryName(_databasePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            var currentVersion = await GetUserVersionAsync(connection, cancellationToken).ConfigureAwait(false);
            if (currentVersion > CurrentSchemaVersion)
            {
                throw new InvalidOperationException(
                    $"Database schema version {currentVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            for (var version = currentVersion; version < CurrentSchemaVersion; version++)
            {
                using var transaction = connection.BeginTransaction();
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = Migrations[version];
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

                command.CommandText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"PRAGMA user_version = {version + 1};");
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var walCommand = connection.CreateCommand())
            {
                walCommand.CommandText = "PRAGMA journal_mode = WAL;";
                await walCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }

            _initialized = true;
        }
        finally
        {
            _initializeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AnnotationRecord?> GetByIdAsync(
        Guid userId,
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        id = id.Trim();
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GetByIdInternalAsync(connection, null, userId, id, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AnnotationRecord>> ListAsync(
        Guid userId,
        string? itemId = null,
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        itemId = itemId?.Trim();

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Annotations
            WHERE UserId = @UserId
              AND (@ItemId IS NULL OR ItemId = @ItemId)
              AND (@IncludeDeleted = 1 OR DeletedAt IS NULL)
            ORDER BY CreatedAt ASC, Id ASC;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", (object?)itemId ?? DBNull.Value);
        command.Parameters.AddWithValue("@IncludeDeleted", includeDeleted ? 1 : 0);

        var results = new List<AnnotationRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<AnnotationRecord> UpsertAsync(
        AnnotationRecord annotation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var saved = await UpsertInternalAsync(
            connection,
            transaction,
            EnsureUtc(_clock()),
            annotation,
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return saved;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AnnotationRecord>> UpsertManyAsync(
        Guid userId,
        IEnumerable<AnnotationRecord> annotations,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(annotations);
        var incoming = annotations.ToList();
        if (incoming.Count == 0)
        {
            return Array.Empty<AnnotationRecord>();
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var now = EnsureUtc(_clock());
        var saved = new List<AnnotationRecord>(incoming.Count);
        foreach (var annotation in incoming)
        {
            ArgumentNullException.ThrowIfNull(annotation);
            saved.Add(await UpsertInternalAsync(
                connection,
                transaction,
                now,
                annotation with { UserId = userId },
                cancellationToken).ConfigureAwait(false));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return saved;
    }

    /// <inheritdoc />
    public async Task<AnnotationRecord?> SoftDeleteAsync(
        Guid userId,
        string id,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        id = id.Trim();
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var existing = await GetByIdInternalAsync(connection, transaction, userId, id, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        if (existing.DeletedAt is not null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return existing;
        }

        var now = EnsureUtc(_clock());
        var saved = existing with
        {
            DeletedAt = now,
            UpdatedAt = now,
            Revision = existing.Revision + 1
        };
        await UpdateAsync(connection, transaction, saved, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return saved;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AnnotationRecord>> GetChangesSinceAsync(
        Guid userId,
        DateTime? since,
        string? itemId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        itemId = itemId?.Trim();

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Annotations
            WHERE UserId = @UserId
              AND (@ItemId IS NULL OR ItemId = @ItemId)
              AND (@Since IS NULL OR UpdatedAt > @Since)
            ORDER BY UpdatedAt ASC, Revision ASC, Id ASC;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", (object?)itemId ?? DBNull.Value);
        command.Parameters.AddWithValue(
            "@Since",
            since is null ? DBNull.Value : FormatUtc(since.Value));

        var results = new List<AnnotationRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<ReadingProgressRecord?> GetProgressAsync(
        Guid userId,
        string itemId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        itemId = itemId.Trim();
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GetProgressInternalAsync(connection, null, userId, itemId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReadingProgressRecord>> ListProgressAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {ProgressSelectColumns}
            FROM ReadingProgress
            WHERE UserId = @UserId
            ORDER BY LastReadAt DESC, ItemId ASC;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));

        var results = new List<ReadingProgressRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadProgressRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<ReadingProgressWriteResult> UpsertProgressAsync(
        ReadingProgressRecord progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentException.ThrowIfNullOrWhiteSpace(progress.ItemId);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var result = await UpsertProgressInternalAsync(
            connection,
            transaction,
            progress,
            EnsureUtc(_clock()),
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReadingProgressWriteResult>> UpsertProgressBatchAsync(
        IReadOnlyList<ReadingProgressRecord> progressList,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(progressList);
        if (progressList.Count == 0)
        {
            return Array.Empty<ReadingProgressWriteResult>();
        }

        foreach (var progress in progressList)
        {
            ArgumentNullException.ThrowIfNull(progress);
            ArgumentException.ThrowIfNullOrWhiteSpace(progress.ItemId);
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var now = EnsureUtc(_clock());
        var results = new List<ReadingProgressWriteResult>(progressList.Count);
        foreach (var progress in progressList)
        {
            results.Add(await UpsertProgressInternalAsync(
                connection,
                transaction,
                progress,
                now,
                cancellationToken).ConfigureAwait(false));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return results;
    }

    private static async Task<ReadingProgressWriteResult> UpsertProgressInternalAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ReadingProgressRecord progress,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var itemId = progress.ItemId.Trim();
        var existing = await GetProgressInternalAsync(
            connection,
            transaction,
            progress.UserId,
            itemId,
            cancellationToken).ConfigureAwait(false);

        var incomingLastReadAt = progress.LastReadAt == default
            ? now
            : EnsureUtc(progress.LastReadAt);

        // A client whose lastReadAt is older than the stored server value is
        // working from a stale snapshot: return the current server state so the
        // client can merge instead of overwriting newer progress.
        if (existing is not null && existing.LastReadAt > incomingLastReadAt)
        {
            return new ReadingProgressWriteResult(existing, true);
        }

        var saved = progress with
        {
            UserId = progress.UserId,
            ItemId = itemId,
            Position = progress.Position ?? string.Empty,
            ChapterTitle = progress.ChapterTitle ?? string.Empty,
            DeviceId = progress.DeviceId ?? string.Empty,
            LastReadAt = incomingLastReadAt,
            UpdatedAt = now,
            Revision = (existing?.Revision ?? 0) + 1
        };

        if (existing is null)
        {
            await InsertProgressAsync(connection, transaction, saved, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await UpdateProgressAsync(connection, transaction, saved, cancellationToken)
                .ConfigureAwait(false);
        }

        return new ReadingProgressWriteResult(saved, false);
    }

    /// <inheritdoc />
    public async Task<FavoriteRecord?> GetFavoriteAsync(
        Guid userId,
        string itemId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        itemId = itemId.Trim();
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GetFavoriteInternalAsync(connection, null, userId, itemId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FavoriteRecord>> ListFavoritesAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {FavoriteSelectColumns}
            FROM Favorites
            WHERE UserId = @UserId
            ORDER BY UpdatedAt ASC, ItemId ASC;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));

        var results = new List<FavoriteRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadFavoriteRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<FavoriteWriteResult> UpsertFavoriteAsync(
        FavoriteRecord favorite,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(favorite);
        ArgumentException.ThrowIfNullOrWhiteSpace(favorite.ItemId);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var result = await UpsertFavoriteInternalAsync(
            connection,
            transaction,
            favorite,
            EnsureUtc(_clock()),
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FavoriteWriteResult>> UpsertFavoriteBatchAsync(
        IReadOnlyList<FavoriteRecord> favorites,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        if (favorites.Count == 0)
        {
            return Array.Empty<FavoriteWriteResult>();
        }

        foreach (var favorite in favorites)
        {
            ArgumentNullException.ThrowIfNull(favorite);
            ArgumentException.ThrowIfNullOrWhiteSpace(favorite.ItemId);
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var now = EnsureUtc(_clock());
        var results = new List<FavoriteWriteResult>(favorites.Count);
        foreach (var favorite in favorites)
        {
            results.Add(await UpsertFavoriteInternalAsync(
                connection,
                transaction,
                favorite,
                now,
                cancellationToken).ConfigureAwait(false));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return results;
    }

    private static async Task<FavoriteWriteResult> UpsertFavoriteInternalAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FavoriteRecord favorite,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var itemId = favorite.ItemId.Trim();
        var existing = await GetFavoriteInternalAsync(
            connection,
            transaction,
            favorite.UserId,
            itemId,
            cancellationToken).ConfigureAwait(false);

        var incomingUpdatedAt = favorite.UpdatedAt == default
            ? now
            : EnsureUtc(favorite.UpdatedAt);

        // A client whose updatedAt is older than the stored value is working
        // from a stale snapshot: return the current server state so the client
        // can reconcile instead of overwriting a newer toggle.
        if (existing is not null && existing.UpdatedAt > incomingUpdatedAt)
        {
            return new FavoriteWriteResult(existing, true);
        }

        var saved = favorite with
        {
            UserId = favorite.UserId,
            ItemId = itemId,
            DeviceId = favorite.DeviceId ?? string.Empty,
            UpdatedAt = incomingUpdatedAt,
            ServerUpdatedAt = now,
            Revision = (existing?.Revision ?? 0) + 1
        };

        if (existing is null)
        {
            await InsertFavoriteAsync(connection, transaction, saved, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await UpdateFavoriteAsync(connection, transaction, saved, cancellationToken)
                .ConfigureAwait(false);
        }

        return new FavoriteWriteResult(saved, false);
    }

    /// <inheritdoc />
    public async Task<ClientDataBlobRecord?> GetBlobAsync(
        Guid userId,
        string itemId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        itemId = itemId.Trim();
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GetBlobInternalAsync(connection, null, userId, itemId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ClientDataBlobWriteResult> UpsertBlobAsync(
        ClientDataBlobRecord blob,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentException.ThrowIfNullOrWhiteSpace(blob.ItemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(blob.Data);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var result = await UpsertBlobInternalAsync(
            connection,
            transaction,
            blob,
            EnsureUtc(_clock()),
            cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ClientDataBlobWriteResult>> UpsertBlobBatchAsync(
        IReadOnlyList<ClientDataBlobRecord> blobs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(blobs);
        if (blobs.Count == 0)
        {
            return Array.Empty<ClientDataBlobWriteResult>();
        }

        foreach (var blob in blobs)
        {
            ArgumentNullException.ThrowIfNull(blob);
            ArgumentException.ThrowIfNullOrWhiteSpace(blob.ItemId);
            ArgumentException.ThrowIfNullOrWhiteSpace(blob.Data);
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var now = EnsureUtc(_clock());
        var results = new List<ClientDataBlobWriteResult>(blobs.Count);
        foreach (var blob in blobs)
        {
            results.Add(await UpsertBlobInternalAsync(
                connection,
                transaction,
                blob,
                now,
                cancellationToken).ConfigureAwait(false));
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return results;
    }

    private static async Task<ClientDataBlobWriteResult> UpsertBlobInternalAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ClientDataBlobRecord blob,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var itemId = blob.ItemId.Trim();
        var existing = await GetBlobInternalAsync(
            connection,
            transaction,
            blob.UserId,
            itemId,
            cancellationToken).ConfigureAwait(false);

        var incomingUpdatedAt = blob.UpdatedAt == default
            ? now
            : EnsureUtc(blob.UpdatedAt);

        // A client whose updatedAt is older than the stored value is working
        // from a stale snapshot: return the current server state so the client
        // can merge instead of overwriting newer data.
        if (existing is not null && existing.UpdatedAt > incomingUpdatedAt)
        {
            return new ClientDataBlobWriteResult(existing, true);
        }

        var saved = blob with
        {
            UserId = blob.UserId,
            ItemId = itemId,
            Data = blob.Data,
            DeviceId = blob.DeviceId ?? string.Empty,
            UpdatedAt = incomingUpdatedAt,
            ServerUpdatedAt = now,
            Revision = (existing?.Revision ?? 0) + 1
        };

        if (existing is null)
        {
            await InsertBlobAsync(connection, transaction, saved, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            await UpdateBlobAsync(connection, transaction, saved, cancellationToken)
                .ConfigureAwait(false);
        }

        return new ClientDataBlobWriteResult(saved, false);
    }

    /// <inheritdoc />
    public async Task<ReadingSessionRecord> StartSessionAsync(
        Guid userId,
        string itemId,
        string deviceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(itemId);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var now = EnsureUtc(_clock());
        var session = new ReadingSessionRecord
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ItemId = itemId.Trim(),
            DeviceId = deviceId ?? string.Empty,
            StartedAt = now,
            LastActivityAt = now,
            EndedAt = null,
            DurationSeconds = 0,
            Status = ReadingSessionStatus.Active
        };

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await InsertSessionAsync(connection, null, session, cancellationToken).ConfigureAwait(false);
        return session;
    }

    /// <inheritdoc />
    public async Task<ReadingSessionRecord?> GetSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await GetSessionInternalAsync(connection, null, userId, sessionId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ReadingSessionUpdateResult> HeartbeatSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var existing = await GetSessionInternalAsync(
            connection,
            transaction,
            userId,
            sessionId,
            cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new ReadingSessionUpdateResult(null, ReadingSessionUpdateOutcome.NotFound);
        }

        if (existing.Status != ReadingSessionStatus.Active)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new ReadingSessionUpdateResult(existing, ReadingSessionUpdateOutcome.AlreadyClosed);
        }

        var saved = existing with
        {
            LastActivityAt = EnsureUtc(_clock())
        };
        await UpdateSessionAsync(connection, transaction, saved, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new ReadingSessionUpdateResult(saved, ReadingSessionUpdateOutcome.Updated);
    }

    /// <inheritdoc />
    public async Task<ReadingSessionUpdateResult> EndSessionAsync(
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var existing = await GetSessionInternalAsync(
            connection,
            transaction,
            userId,
            sessionId,
            cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new ReadingSessionUpdateResult(null, ReadingSessionUpdateOutcome.NotFound);
        }

        if (existing.Status != ReadingSessionStatus.Active)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new ReadingSessionUpdateResult(existing, ReadingSessionUpdateOutcome.AlreadyClosed);
        }

        var now = EnsureUtc(_clock());
        var saved = existing with
        {
            LastActivityAt = now,
            EndedAt = now,
            DurationSeconds = ComputeDurationSeconds(existing.StartedAt, now),
            Status = ReadingSessionStatus.Ended
        };
        await UpdateSessionAsync(connection, transaction, saved, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new ReadingSessionUpdateResult(saved, ReadingSessionUpdateOutcome.Updated);
    }

    /// <inheritdoc />
    public async Task<int> CloseInactiveSessionsAsync(
        TimeSpan inactivityTimeout,
        CancellationToken cancellationToken = default)
    {
        if (inactivityTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(inactivityTimeout),
                inactivityTimeout,
                "Inactivity timeout must be positive.");
        }

        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var cutoff = EnsureUtc(_clock()) - inactivityTimeout;
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();

        var expired = new List<ReadingSessionRecord>();
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = $"""
                SELECT {SessionSelectColumns}
                FROM ReadingSessions
                WHERE Status = @Status AND LastActivityAt <= @Cutoff
                ORDER BY LastActivityAt ASC, Id ASC;
                """;
            command.Parameters.AddWithValue("@Status", ToContractSessionStatus(ReadingSessionStatus.Active));
            command.Parameters.AddWithValue("@Cutoff", FormatUtc(cutoff));

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                expired.Add(ReadSessionRecord(reader));
            }
        }

        foreach (var session in expired)
        {
            var endedAt = session.LastActivityAt;
            var closed = session with
            {
                EndedAt = endedAt,
                DurationSeconds = ComputeDurationSeconds(session.StartedAt, endedAt),
                Status = ReadingSessionStatus.TimedOut
            };
            await UpdateSessionAsync(connection, transaction, closed, cancellationToken)
                .ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return expired.Count;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReadingSessionRecord>> ListSessionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SessionSelectColumns}
            FROM ReadingSessions
            WHERE UserId = @UserId
            ORDER BY StartedAt ASC, Id ASC;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));

        var results = new List<ReadingSessionRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadSessionRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<int> CountFinishedBooksAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*)
            FROM ReadingProgress
            WHERE UserId = @UserId AND IsFinished = 1;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public async Task CreateBackupAsync(string destinationPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var fullDestination = Path.GetFullPath(destinationPath);
        if (string.Equals(fullDestination, _databasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Backup destination must differ from the database path.");
        }

        var directory = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(fullDestination))
        {
            File.Delete(fullDestination);
        }

        var destinationBuilder = new SqliteConnectionStringBuilder
        {
            DataSource = fullDestination,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        };

        await using var source = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var destination = new SqliteConnection(destinationBuilder.ToString());
        await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
        source.BackupDatabase(destination);
    }

    /// <inheritdoc />
    public async Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public async Task<AdminDatabaseDiagnosticsDto> GetDatabaseDiagnosticsAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var schemaVersion = await GetUserVersionAsync(connection, cancellationToken).ConfigureAwait(false);
        var integrityOk = await CheckIntegrityInternalAsync(connection, cancellationToken).ConfigureAwait(false);
        var diagnostics = new AdminDatabaseDiagnosticsDto
        {
            DatabaseSizeBytes = GetFileSize(_databasePath),
            WalSizeBytes = GetFileSize(_databasePath + "-wal"),
            ShmSizeBytes = GetFileSize(_databasePath + "-shm"),
            SchemaVersion = schemaVersion,
            CurrentSchemaVersion = CurrentSchemaVersion,
            IntegrityOk = integrityOk,
            AnnotationsCount = await CountRowsAsync(connection, "Annotations", cancellationToken)
                .ConfigureAwait(false),
            ReadingProgressCount = await CountRowsAsync(connection, "ReadingProgress", cancellationToken)
                .ConfigureAwait(false),
            ClientDataBlobsCount = await CountRowsAsync(connection, "ClientDataBlobs", cancellationToken)
                .ConfigureAwait(false),
            ReadingSessionsCount = await CountRowsAsync(connection, "ReadingSessions", cancellationToken)
                .ConfigureAwait(false),
            ActiveReadingSessionsCount = await CountActiveSessionsAsync(connection, cancellationToken)
                .ConfigureAwait(false),
            FavoritesCount = await CountRowsAsync(connection, "Favorites", cancellationToken)
                .ConfigureAwait(false)
        };
        return diagnostics;
    }

    /// <inheritdoc />
    public async Task RestoreBackupAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var fullSource = Path.GetFullPath(sourcePath);
        if (string.Equals(fullSource, _databasePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Backup source must differ from the live database path.");
        }

        if (!File.Exists(fullSource))
        {
            throw new InvalidDataException("Backup file does not exist.");
        }

        int sourceVersion;
        try
        {
            var sourceBuilder = new SqliteConnectionStringBuilder
            {
                DataSource = fullSource,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            };

            await using var source = new SqliteConnection(sourceBuilder.ToString());
            await source.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (!await CheckIntegrityInternalAsync(source, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidDataException("Backup integrity check failed.");
            }

            sourceVersion = await GetUserVersionAsync(source, cancellationToken).ConfigureAwait(false);
            if (sourceVersion <= 0)
            {
                throw new InvalidDataException("Backup does not contain a Jellybris database schema.");
            }

            if (sourceVersion > CurrentSchemaVersion)
            {
                throw new InvalidDataException(
                    $"Backup schema version {sourceVersion} is newer than supported version {CurrentSchemaVersion}.");
            }

            await InitializeAsync(cancellationToken).ConfigureAwait(false);
            await using (var destination = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false))
            {
                source.BackupDatabase(destination);
            }
        }
        catch (SqliteException exception)
        {
            throw new InvalidDataException("Backup is not a valid SQLite database.", exception);
        }

        SqliteConnection.ClearAllPools();
        if (sourceVersion < CurrentSchemaVersion)
        {
            _initialized = false;
            await InitializeAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _initialized = true;
        }
    }

    /// <inheritdoc />
    public async Task<AdminUserCountsDto> GetUserDataCountsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await ReadUserCountsAsync(connection, userId, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, AdminUserCountsDto>> GetAllUserDataCountsAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var result = new Dictionary<Guid, AdminUserCountsDto>();
        await AccumulateUserCountsAsync(
            connection,
            result,
            "SELECT UserId, COUNT(*) FROM Annotations GROUP BY UserId;",
            (counts, value) => counts.AnnotationsCount = value,
            cancellationToken).ConfigureAwait(false);
        await AccumulateUserCountsAsync(
            connection,
            result,
            "SELECT UserId, COUNT(*) FROM ReadingProgress GROUP BY UserId;",
            (counts, value) => counts.ReadingProgressCount = value,
            cancellationToken).ConfigureAwait(false);
        await AccumulateUserCountsAsync(
            connection,
            result,
            "SELECT UserId, COUNT(*) FROM ClientDataBlobs GROUP BY UserId;",
            (counts, value) => counts.ClientDataBlobsCount = value,
            cancellationToken).ConfigureAwait(false);
        await AccumulateUserCountsAsync(
            connection,
            result,
            "SELECT UserId, COUNT(*) FROM ReadingSessions GROUP BY UserId;",
            (counts, value) => counts.ReadingSessionsCount = value,
            cancellationToken).ConfigureAwait(false);
        await AccumulateUserCountsAsync(
            connection,
            result,
            "SELECT UserId, COUNT(*) FROM ReadingSessions WHERE LOWER(Status) = 'active' GROUP BY UserId;",
            (counts, value) => counts.ActiveReadingSessionsCount = value,
            cancellationToken).ConfigureAwait(false);
        await AccumulateUserCountsAsync(
            connection,
            result,
            "SELECT UserId, COUNT(*) FROM Favorites GROUP BY UserId;",
            (counts, value) => counts.FavoritesCount = value,
            cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AnnotationRecord>> ListUserAnnotationsAsync(
        Guid userId,
        bool includeDeleted = true,
        CancellationToken cancellationToken = default) =>
        ListAsync(userId, itemId: null, includeDeleted, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<ReadingProgressRecord>> ListUserProgressAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        ListProgressAsync(userId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ClientDataBlobRecord>> ListUserBlobsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {BlobSelectColumns}
            FROM ClientDataBlobs
            WHERE UserId = @UserId
            ORDER BY UpdatedAt DESC, ItemId ASC;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        var results = new List<ClientDataBlobRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(ReadBlobRecord(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReadingSessionRecord>> ListUserSessionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        ListSessionsAsync(userId, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<FavoriteRecord>> ListUserFavoritesAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        ListFavoritesAsync(userId, cancellationToken);

    /// <inheritdoc />
    public async Task<int> DeleteUserDataAsync(
        Guid userId,
        string module,
        string? itemId = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        var normalized = (module ?? string.Empty).Trim().ToLowerInvariant();
        string[] tables = normalized switch
        {
            "annotations" => ["Annotations"],
            "progress" => ["ReadingProgress"],
            "blobs" => ["ClientDataBlobs"],
            "sessions" => ["ReadingSessions"],
            "favorites" => ["Favorites"],
            "all" => ["Annotations", "ReadingProgress", "ClientDataBlobs", "ReadingSessions", "Favorites"],
            _ => throw new ArgumentException($"Unsupported user data module '{module}'.", nameof(module))
        };
        var filterItem = normalized != "all" && !string.IsNullOrWhiteSpace(itemId);
        var normalizedItem = itemId?.Trim();

        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = connection.BeginTransaction();
        var total = 0;
        foreach (var table in tables)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $"DELETE FROM {table} WHERE UserId = @UserId"
                + (filterItem ? " AND ItemId = @ItemId" : string.Empty) + ";";
            command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
            if (filterItem)
            {
                command.Parameters.AddWithValue("@ItemId", normalizedItem!);
            }

            total += await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (normalized == "all")
        {
            await using var bump = connection.CreateCommand();
            bump.Transaction = transaction;
            bump.CommandText = """
                INSERT INTO SyncState (UserId, DataEpoch, WipedAt)
                VALUES (@UserId, 1, @WipedAt)
                ON CONFLICT(UserId) DO UPDATE SET
                    DataEpoch = DataEpoch + 1,
                    WipedAt = excluded.WipedAt;
                """;
            bump.Parameters.AddWithValue("@UserId", userId.ToString("D"));
            bump.Parameters.AddWithValue("@WipedAt", _clock().ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            await bump.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return total;
    }

    /// <inheritdoc />
    public async Task<UserSyncStateDto> GetSyncStateAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT DataEpoch, WipedAt FROM SyncState WHERE UserId = @UserId;";
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new UserSyncStateDto { UserId = userId };
        }

        DateTime? wipedAt = null;
        if (!reader.IsDBNull(1))
        {
            var raw = reader.GetString(1);
            if (DateTime.TryParse(
                    raw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out var parsed))
            {
                wipedAt = parsed.ToUniversalTime();
            }
        }

        return new UserSyncStateDto
        {
            UserId = userId,
            DataEpoch = reader.GetInt32(0),
            WipedAt = wipedAt
        };
    }

    private static async Task<AdminUserCountsDto> ReadUserCountsAsync(
        SqliteConnection connection,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM Annotations WHERE UserId = @UserId),
                (SELECT COUNT(*) FROM ReadingProgress WHERE UserId = @UserId),
                (SELECT COUNT(*) FROM ClientDataBlobs WHERE UserId = @UserId),
                (SELECT COUNT(*) FROM ReadingSessions WHERE UserId = @UserId),
                (SELECT COUNT(*) FROM ReadingSessions WHERE UserId = @UserId AND LOWER(Status) = 'active'),
                (SELECT COUNT(*) FROM Favorites WHERE UserId = @UserId);
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        var counts = new AdminUserCountsDto();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            counts.AnnotationsCount = reader.GetInt32(0);
            counts.ReadingProgressCount = reader.GetInt32(1);
            counts.ClientDataBlobsCount = reader.GetInt32(2);
            counts.ReadingSessionsCount = reader.GetInt32(3);
            counts.ActiveReadingSessionsCount = reader.GetInt32(4);
            counts.FavoritesCount = reader.GetInt32(5);
        }

        return counts;
    }

    private static async Task AccumulateUserCountsAsync(
        SqliteConnection connection,
        Dictionary<Guid, AdminUserCountsDto> target,
        string sql,
        Action<AdminUserCountsDto, int> apply,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParse(reader.GetString(0), out var userId))
            {
                continue;
            }

            if (!target.TryGetValue(userId, out var counts))
            {
                counts = new AdminUserCountsDto();
                target[userId] = counts;
            }

            apply(counts, Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture));
        }
    }

    private static async Task<bool> CheckIntegrityInternalAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<int> CountRowsAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {tableName};";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountActiveSessionsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM ReadingSessions WHERE LOWER(Status) = 'active';";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static long GetFileSize(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA foreign_keys = ON;";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static async Task<int> GetUserVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static async Task<AnnotationRecord?> GetByIdInternalAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        Guid userId,
        string id,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM Annotations
            WHERE UserId = @UserId AND Id = @Id;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        command.Parameters.AddWithValue("@Id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadRecord(reader)
            : null;
    }

    private async Task<AnnotationRecord> UpsertInternalAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DateTime now,
        AnnotationRecord incoming,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(incoming.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(incoming.ItemId);
        var normalizedId = incoming.Id.Trim();

        var existing = await GetByIdInternalAsync(
            connection,
            transaction,
            incoming.UserId,
            normalizedId,
            cancellationToken).ConfigureAwait(false);

        var createdAt = existing?.CreatedAt
            ?? (incoming.CreatedAt == default ? now : EnsureUtc(incoming.CreatedAt));

        var saved = incoming with
        {
            Id = normalizedId,
            ItemId = incoming.ItemId.Trim(),
            Format = incoming.Format ?? string.Empty,
            CfiStart = incoming.CfiStart ?? string.Empty,
            CfiEnd = incoming.CfiEnd ?? string.Empty,
            Rects = incoming.Rects?.ToArray() ?? Array.Empty<double>(),
            SelectedText = incoming.SelectedText ?? string.Empty,
            Note = incoming.Note ?? string.Empty,
            CreatedAt = createdAt,
            UpdatedAt = now,
            DeletedAt = incoming.DeletedAt is null ? null : EnsureUtc(incoming.DeletedAt.Value),
            Revision = (existing?.Revision ?? 0) + 1
        };

        if (existing is null)
        {
            await InsertAsync(connection, transaction, saved, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await UpdateAsync(connection, transaction, saved, cancellationToken).ConfigureAwait(false);
        }

        return saved;
    }

    private static async Task InsertAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        AnnotationRecord record,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Annotations (
                Id, UserId, ItemId, Kind, Format, CfiStart, CfiEnd, Page,
                Rects, SelectedText, Note, Color, CreatedAt, UpdatedAt, DeletedAt, Revision
            ) VALUES (
                @Id, @UserId, @ItemId, @Kind, @Format, @CfiStart, @CfiEnd, @Page,
                @Rects, @SelectedText, @Note, @Color, @CreatedAt, @UpdatedAt, @DeletedAt, @Revision
            );
            """;
        BindRecord(command, record);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpdateAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        AnnotationRecord record,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE Annotations SET
                ItemId = @ItemId,
                Kind = @Kind,
                Format = @Format,
                CfiStart = @CfiStart,
                CfiEnd = @CfiEnd,
                Page = @Page,
                Rects = @Rects,
                SelectedText = @SelectedText,
                Note = @Note,
                Color = @Color,
                CreatedAt = @CreatedAt,
                UpdatedAt = @UpdatedAt,
                DeletedAt = @DeletedAt,
                Revision = @Revision
            WHERE UserId = @UserId AND Id = @Id;
            """;
        BindRecord(command, record);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindRecord(SqliteCommand command, AnnotationRecord record)
    {
        command.Parameters.AddWithValue("@Id", record.Id);
        command.Parameters.AddWithValue("@UserId", record.UserId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", record.ItemId);
        command.Parameters.AddWithValue("@Kind", ToContractKind(record.Kind));
        command.Parameters.AddWithValue("@Format", record.Format);
        command.Parameters.AddWithValue("@CfiStart", record.CfiStart);
        command.Parameters.AddWithValue("@CfiEnd", record.CfiEnd);
        command.Parameters.AddWithValue("@Page", record.Page);
        command.Parameters.AddWithValue("@Rects", JsonSerializer.Serialize(record.Rects));
        command.Parameters.AddWithValue("@SelectedText", record.SelectedText);
        command.Parameters.AddWithValue("@Note", record.Note);
        command.Parameters.AddWithValue("@Color", record.Color);
        command.Parameters.AddWithValue("@CreatedAt", FormatUtc(record.CreatedAt));
        command.Parameters.AddWithValue("@UpdatedAt", FormatUtc(record.UpdatedAt));
        command.Parameters.AddWithValue(
            "@DeletedAt",
            record.DeletedAt is null ? DBNull.Value : FormatUtc(record.DeletedAt.Value));
        command.Parameters.AddWithValue("@Revision", record.Revision);
    }

    private static AnnotationRecord ReadRecord(SqliteDataReader reader)
    {
        var rectsJson = reader.GetString(8);
        IReadOnlyList<double> rects;
        try
        {
            rects = JsonSerializer.Deserialize<List<double>>(rectsJson) ?? new List<double>();
        }
        catch (JsonException)
        {
            rects = Array.Empty<double>();
        }

        return new AnnotationRecord
        {
            Id = reader.GetString(0),
            UserId = Guid.Parse(reader.GetString(1)),
            ItemId = reader.GetString(2),
            Kind = ParseContractKind(reader.GetString(3)),
            Format = reader.GetString(4),
            CfiStart = reader.GetString(5),
            CfiEnd = reader.GetString(6),
            Page = reader.GetInt32(7),
            Rects = rects,
            SelectedText = reader.GetString(9),
            Note = reader.GetString(10),
            Color = reader.GetInt64(11),
            CreatedAt = ParseUtc(reader.GetString(12)),
            UpdatedAt = ParseUtc(reader.GetString(13)),
            DeletedAt = reader.IsDBNull(14) ? null : ParseUtc(reader.GetString(14)),
            Revision = reader.GetInt32(15)
        };
    }

    private static async Task<ReadingProgressRecord?> GetProgressInternalAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        Guid userId,
        string itemId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {ProgressSelectColumns}
            FROM ReadingProgress
            WHERE UserId = @UserId AND ItemId = @ItemId;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", itemId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadProgressRecord(reader)
            : null;
    }

    private static async Task InsertProgressAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ReadingProgressRecord progress,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ReadingProgress (
                UserId, ItemId, Percentage, Position, IsFinished, CurrentPage, TotalPages,
                ChapterIndex, ChapterTitle, PageInChapter, TotalPagesInChapter, DeviceId,
                LastReadAt, UpdatedAt, Revision
            ) VALUES (
                @UserId, @ItemId, @Percentage, @Position, @IsFinished, @CurrentPage, @TotalPages,
                @ChapterIndex, @ChapterTitle, @PageInChapter, @TotalPagesInChapter, @DeviceId,
                @LastReadAt, @UpdatedAt, @Revision
            );
            """;
        BindProgressRecord(command, progress);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpdateProgressAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ReadingProgressRecord progress,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE ReadingProgress SET
                Percentage = @Percentage,
                Position = @Position,
                IsFinished = @IsFinished,
                CurrentPage = @CurrentPage,
                TotalPages = @TotalPages,
                ChapterIndex = @ChapterIndex,
                ChapterTitle = @ChapterTitle,
                PageInChapter = @PageInChapter,
                TotalPagesInChapter = @TotalPagesInChapter,
                DeviceId = @DeviceId,
                LastReadAt = @LastReadAt,
                UpdatedAt = @UpdatedAt,
                Revision = @Revision
            WHERE UserId = @UserId AND ItemId = @ItemId;
            """;
        BindProgressRecord(command, progress);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindProgressRecord(SqliteCommand command, ReadingProgressRecord progress)
    {
        command.Parameters.AddWithValue("@UserId", progress.UserId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", progress.ItemId);
        command.Parameters.AddWithValue("@Percentage", progress.Percentage);
        command.Parameters.AddWithValue("@Position", progress.Position);
        command.Parameters.AddWithValue("@IsFinished", progress.IsFinished ? 1 : 0);
        command.Parameters.AddWithValue("@CurrentPage", progress.CurrentPage);
        command.Parameters.AddWithValue("@TotalPages", progress.TotalPages);
        command.Parameters.AddWithValue("@ChapterIndex", progress.ChapterIndex);
        command.Parameters.AddWithValue("@ChapterTitle", progress.ChapterTitle);
        command.Parameters.AddWithValue("@PageInChapter", progress.PageInChapter);
        command.Parameters.AddWithValue("@TotalPagesInChapter", progress.TotalPagesInChapter);
        command.Parameters.AddWithValue("@DeviceId", progress.DeviceId);
        command.Parameters.AddWithValue("@LastReadAt", FormatUtc(progress.LastReadAt));
        command.Parameters.AddWithValue("@UpdatedAt", FormatUtc(progress.UpdatedAt));
        command.Parameters.AddWithValue("@Revision", progress.Revision);
    }

    private static ReadingProgressRecord ReadProgressRecord(SqliteDataReader reader) => new()
    {
        UserId = Guid.Parse(reader.GetString(0)),
        ItemId = reader.GetString(1),
        Percentage = reader.GetDouble(2),
        Position = reader.GetString(3),
        IsFinished = reader.GetInt32(4) != 0,
        CurrentPage = reader.GetInt32(5),
        TotalPages = reader.GetInt32(6),
        ChapterIndex = reader.GetInt32(7),
        ChapterTitle = reader.GetString(8),
        PageInChapter = reader.GetInt32(9),
        TotalPagesInChapter = reader.GetInt32(10),
        DeviceId = reader.GetString(11),
        LastReadAt = ParseUtc(reader.GetString(12)),
        UpdatedAt = ParseUtc(reader.GetString(13)),
        Revision = reader.GetInt32(14)
    };

    private static async Task<FavoriteRecord?> GetFavoriteInternalAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        Guid userId,
        string itemId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {FavoriteSelectColumns}
            FROM Favorites
            WHERE UserId = @UserId AND ItemId = @ItemId;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", itemId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadFavoriteRecord(reader)
            : null;
    }

    private static async Task InsertFavoriteAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FavoriteRecord favorite,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO Favorites (
                UserId, ItemId, IsFavorite, DeviceId, UpdatedAt, ServerUpdatedAt, Revision
            ) VALUES (
                @UserId, @ItemId, @IsFavorite, @DeviceId, @UpdatedAt, @ServerUpdatedAt, @Revision
            );
            """;
        BindFavoriteRecord(command, favorite);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpdateFavoriteAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        FavoriteRecord favorite,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE Favorites SET
                IsFavorite = @IsFavorite,
                DeviceId = @DeviceId,
                UpdatedAt = @UpdatedAt,
                ServerUpdatedAt = @ServerUpdatedAt,
                Revision = @Revision
            WHERE UserId = @UserId AND ItemId = @ItemId;
            """;
        BindFavoriteRecord(command, favorite);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindFavoriteRecord(SqliteCommand command, FavoriteRecord favorite)
    {
        command.Parameters.AddWithValue("@UserId", favorite.UserId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", favorite.ItemId);
        command.Parameters.AddWithValue("@IsFavorite", favorite.IsFavorite ? 1 : 0);
        command.Parameters.AddWithValue("@DeviceId", favorite.DeviceId);
        command.Parameters.AddWithValue("@UpdatedAt", FormatUtc(favorite.UpdatedAt));
        command.Parameters.AddWithValue("@ServerUpdatedAt", FormatUtc(favorite.ServerUpdatedAt));
        command.Parameters.AddWithValue("@Revision", favorite.Revision);
    }

    private static FavoriteRecord ReadFavoriteRecord(SqliteDataReader reader) => new()
    {
        UserId = Guid.Parse(reader.GetString(0)),
        ItemId = reader.GetString(1),
        IsFavorite = reader.GetInt32(2) != 0,
        DeviceId = reader.GetString(3),
        UpdatedAt = ParseUtc(reader.GetString(4)),
        ServerUpdatedAt = ParseUtc(reader.GetString(5)),
        Revision = reader.GetInt32(6)
    };

    private static async Task<ClientDataBlobRecord?> GetBlobInternalAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        Guid userId,
        string itemId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {BlobSelectColumns}
            FROM ClientDataBlobs
            WHERE UserId = @UserId AND ItemId = @ItemId;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", itemId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadBlobRecord(reader)
            : null;
    }

    private static async Task InsertBlobAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ClientDataBlobRecord blob,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ClientDataBlobs (
                UserId, ItemId, Data, DeviceId, UpdatedAt, ServerUpdatedAt, Revision
            ) VALUES (
                @UserId, @ItemId, @Data, @DeviceId, @UpdatedAt, @ServerUpdatedAt, @Revision
            );
            """;
        BindBlobRecord(command, blob);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpdateBlobAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ClientDataBlobRecord blob,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE ClientDataBlobs SET
                Data = @Data,
                DeviceId = @DeviceId,
                UpdatedAt = @UpdatedAt,
                ServerUpdatedAt = @ServerUpdatedAt,
                Revision = @Revision
            WHERE UserId = @UserId AND ItemId = @ItemId;
            """;
        BindBlobRecord(command, blob);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindBlobRecord(SqliteCommand command, ClientDataBlobRecord blob)
    {
        command.Parameters.AddWithValue("@UserId", blob.UserId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", blob.ItemId);
        command.Parameters.AddWithValue("@Data", blob.Data);
        command.Parameters.AddWithValue("@DeviceId", blob.DeviceId);
        command.Parameters.AddWithValue("@UpdatedAt", FormatUtc(blob.UpdatedAt));
        command.Parameters.AddWithValue("@ServerUpdatedAt", FormatUtc(blob.ServerUpdatedAt));
        command.Parameters.AddWithValue("@Revision", blob.Revision);
    }

    private static ClientDataBlobRecord ReadBlobRecord(SqliteDataReader reader) => new()
    {
        UserId = Guid.Parse(reader.GetString(0)),
        ItemId = reader.GetString(1),
        Data = reader.GetString(2),
        DeviceId = reader.GetString(3),
        UpdatedAt = ParseUtc(reader.GetString(4)),
        ServerUpdatedAt = ParseUtc(reader.GetString(5)),
        Revision = reader.GetInt32(6)
    };

    private static async Task<ReadingSessionRecord?> GetSessionInternalAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT {SessionSelectColumns}
            FROM ReadingSessions
            WHERE UserId = @UserId AND Id = @Id;
            """;
        command.Parameters.AddWithValue("@UserId", userId.ToString("D"));
        command.Parameters.AddWithValue("@Id", sessionId.ToString("D"));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadSessionRecord(reader)
            : null;
    }

    private static async Task InsertSessionAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        ReadingSessionRecord session,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO ReadingSessions (
                Id, UserId, ItemId, DeviceId, StartedAt, LastActivityAt,
                EndedAt, DurationSeconds, Status
            ) VALUES (
                @Id, @UserId, @ItemId, @DeviceId, @StartedAt, @LastActivityAt,
                @EndedAt, @DurationSeconds, @Status
            );
            """;
        BindSessionRecord(command, session);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpdateSessionAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ReadingSessionRecord session,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE ReadingSessions SET
                LastActivityAt = @LastActivityAt,
                EndedAt = @EndedAt,
                DurationSeconds = @DurationSeconds,
                Status = @Status
            WHERE UserId = @UserId AND Id = @Id;
            """;
        BindSessionRecord(command, session);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void BindSessionRecord(SqliteCommand command, ReadingSessionRecord session)
    {
        command.Parameters.AddWithValue("@Id", session.Id.ToString("D"));
        command.Parameters.AddWithValue("@UserId", session.UserId.ToString("D"));
        command.Parameters.AddWithValue("@ItemId", session.ItemId);
        command.Parameters.AddWithValue("@DeviceId", session.DeviceId);
        command.Parameters.AddWithValue("@StartedAt", FormatUtc(session.StartedAt));
        command.Parameters.AddWithValue("@LastActivityAt", FormatUtc(session.LastActivityAt));
        command.Parameters.AddWithValue(
            "@EndedAt",
            session.EndedAt is null ? DBNull.Value : FormatUtc(session.EndedAt.Value));
        command.Parameters.AddWithValue("@DurationSeconds", session.DurationSeconds);
        command.Parameters.AddWithValue("@Status", ToContractSessionStatus(session.Status));
    }

    private static ReadingSessionRecord ReadSessionRecord(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(0)),
        UserId = Guid.Parse(reader.GetString(1)),
        ItemId = reader.GetString(2),
        DeviceId = reader.GetString(3),
        StartedAt = ParseUtc(reader.GetString(4)),
        LastActivityAt = ParseUtc(reader.GetString(5)),
        EndedAt = reader.IsDBNull(6) ? null : ParseUtc(reader.GetString(6)),
        DurationSeconds = reader.GetInt64(7),
        Status = ParseContractSessionStatus(reader.GetString(8))
    };

    private static long ComputeDurationSeconds(DateTime startedAt, DateTime endedAt) =>
        (long)Math.Max(0d, (endedAt - startedAt).TotalSeconds);

    private static string ToContractSessionStatus(ReadingSessionStatus status) => status switch
    {
        ReadingSessionStatus.Active => "active",
        ReadingSessionStatus.Ended => "ended",
        ReadingSessionStatus.TimedOut => "timed_out",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported reading session status.")
    };

    private static ReadingSessionStatus ParseContractSessionStatus(string value) => value switch
    {
        "active" => ReadingSessionStatus.Active,
        "ended" => ReadingSessionStatus.Ended,
        "timed_out" => ReadingSessionStatus.TimedOut,
        _ => throw new InvalidOperationException($"Unsupported reading session status '{value}'.")
    };

    private static string ToContractKind(AnnotationKind kind) => kind switch
    {
        AnnotationKind.Highlight => "highlight",
        AnnotationKind.Note => "note",
        AnnotationKind.Bookmark => "bookmark",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported annotation kind.")
    };

    private static AnnotationKind ParseContractKind(string value) => value switch
    {
        "highlight" => AnnotationKind.Highlight,
        "note" => AnnotationKind.Note,
        "bookmark" => AnnotationKind.Bookmark,
        _ => throw new InvalidOperationException($"Unsupported annotation kind '{value}'.")
    };

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static string FormatUtc(DateTime value) =>
        EnsureUtc(value).ToString("O", CultureInfo.InvariantCulture);

    private static DateTime ParseUtc(string value) =>
        EnsureUtc(DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
}
