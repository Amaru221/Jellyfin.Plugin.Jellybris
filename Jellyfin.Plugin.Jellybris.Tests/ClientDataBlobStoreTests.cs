using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ClientDataBlobStoreTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string ItemA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ItemB = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";

    [Fact]
    public async Task InitializeAsync_CreatesV3SchemaWithBlobIndices()
    {
        using var db = new SqliteTestDatabase();
        var store = new SqliteAnnotationStore(db.DatabasePath);

        await store.InitializeAsync();
        await store.InitializeAsync();

        Assert.True(await store.CheckIntegrityAsync());
        await using var connection = new SqliteConnection($"Data Source={db.DatabasePath}");
        await connection.OpenAsync();

        await using (var versionCommand = connection.CreateCommand())
        {
            versionCommand.CommandText = "PRAGMA user_version;";
            Assert.Equal(SqliteAnnotationStore.CurrentSchemaVersion, Convert.ToInt32(await versionCommand.ExecuteScalarAsync()));
            Assert.Equal(6, SqliteAnnotationStore.CurrentSchemaVersion);
        }

        await using (var indexCommand = connection.CreateCommand())
        {
            indexCommand.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'ClientDataBlobs';";
            var indices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await indexCommand.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                indices.Add(reader.GetString(0));
            }

            Assert.Contains("IX_ClientDataBlobs_UserId_ItemId", indices);
            Assert.Contains("IX_ClientDataBlobs_UserId_UpdatedAt", indices);
            Assert.Contains("IX_ClientDataBlobs_UpdatedAt", indices);
        }
    }

    [Fact]
    public async Task InitializeAsync_MigratesV2DatabaseAndPreservesProgress()
    {
        using var db = new SqliteTestDatabase();
        await using (var connection = new SqliteConnection($"Data Source={db.DatabasePath}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE Annotations (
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
                CREATE TABLE ReadingProgress (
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
                INSERT INTO ReadingProgress (
                    UserId, ItemId, Percentage, Position, IsFinished, CurrentPage, TotalPages,
                    ChapterIndex, ChapterTitle, PageInChapter, TotalPagesInChapter, DeviceId,
                    LastReadAt, UpdatedAt, Revision
                ) VALUES (
                    '11111111-1111-1111-1111-111111111111',
                    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
                    42.5, 'cfi', 0, 12, 40, 3, 'Chapter Four', 2, 9, 'device-a',
                    '2026-12-16T10:00:00.0000000Z', '2026-12-16T10:00:00.0000000Z', 1
                );
                PRAGMA user_version = 2;
                """;
            await command.ExecuteNonQueryAsync();
        }

        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        await store.InitializeAsync();

        await using (var connection = new SqliteConnection($"Data Source={db.DatabasePath}"))
        {
            await connection.OpenAsync();
            await using var versionCommand = connection.CreateCommand();
            versionCommand.CommandText = "PRAGMA user_version;";
            Assert.Equal(SqliteAnnotationStore.CurrentSchemaVersion, Convert.ToInt32(await versionCommand.ExecuteScalarAsync()));

            await using var tableCommand = connection.CreateCommand();
            tableCommand.CommandText =
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'ClientDataBlobs';";
            Assert.Equal(1, Convert.ToInt32(await tableCommand.ExecuteScalarAsync()));
        }

        var progress = await store.GetProgressAsync(UserA, ItemA);
        Assert.NotNull(progress);
        Assert.Equal(42.5, progress.Percentage);
        Assert.Equal("Chapter Four", progress.ChapterTitle);

        var blob = await store.UpsertBlobAsync(NewBlob(UserA, ItemA, """{"theme":"sepia"}"""));
        Assert.False(blob.Conflict);
        Assert.Equal(1, blob.Record.Revision);
        Assert.NotNull(await store.GetBlobAsync(UserA, ItemA));
        Assert.NotNull(await store.GetProgressAsync(UserA, ItemA));
    }

    [Fact]
    public async Task UpsertBlobAsync_StoresLiteralJsonAndRoundTripsMetadata()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        const string literalJson = """
            {"z": [3, 2, 1], "quote": "cita con \"comillas\" y ñ", "nested": {"b": true, "a": null}}
            """;
        var clientUpdatedAt = clock.UtcNow.AddMinutes(-20);

        var first = await store.UpsertBlobAsync(new ClientDataBlobRecord
        {
            UserId = UserA,
            ItemId = $" {ItemA} ",
            Data = literalJson,
            DeviceId = "device-a",
            UpdatedAt = clientUpdatedAt
        });

        Assert.False(first.Conflict);
        var saved = first.Record;
        Assert.Equal(1, saved.Revision);
        Assert.Equal(ItemA, saved.ItemId);
        Assert.Equal(literalJson, saved.Data);
        Assert.Equal(clientUpdatedAt, saved.UpdatedAt);
        Assert.Equal(clock.UtcNow, saved.ServerUpdatedAt);

        var loaded = await store.GetBlobAsync(UserA, ItemA);
        Assert.NotNull(loaded);
        Assert.Equal(saved, loaded);
        Assert.Equal(literalJson, loaded.Data);

        clock.Advance(TimeSpan.FromMinutes(5));
        var nextUpdatedAt = clock.UtcNow;
        const string updatedJson = """{"theme":"dark","fontSize":1.25}""";
        var second = await store.UpsertBlobAsync(loaded with
        {
            Data = updatedJson,
            DeviceId = "device-b",
            UpdatedAt = nextUpdatedAt
        });

        Assert.False(second.Conflict);
        Assert.Equal(2, second.Record.Revision);
        Assert.Equal(updatedJson, second.Record.Data);
        Assert.Equal("device-b", second.Record.DeviceId);
        Assert.Equal(nextUpdatedAt, second.Record.UpdatedAt);
        Assert.Equal(clock.UtcNow, second.Record.ServerUpdatedAt);
        Assert.Equal(second.Record, await store.GetBlobAsync(UserA, ItemA));
    }

    [Fact]
    public async Task UpsertBlobAsync_UsesServerClockWhenUpdatedAtOmitted()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        var saved = await store.UpsertBlobAsync(new ClientDataBlobRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Data = "{}",
            UpdatedAt = default
        });

        Assert.False(saved.Conflict);
        Assert.Equal(clock.UtcNow, saved.Record.UpdatedAt);
        Assert.Equal(clock.UtcNow, saved.Record.ServerUpdatedAt);
        Assert.Equal("{}", saved.Record.Data);
        Assert.Equal(string.Empty, saved.Record.DeviceId);
    }

    [Fact]
    public async Task UpsertBlobAsync_ConflictsOnStaleUpdatedAtWithoutOverwriting()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var serverUpdatedAt = clock.UtcNow;

        var created = await store.UpsertBlobAsync(new ClientDataBlobRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Data = """{"theme":"sepia","source":"server"}""",
            DeviceId = "server-device",
            UpdatedAt = serverUpdatedAt
        });
        clock.Advance(TimeSpan.FromMinutes(1));

        var stale = await store.UpsertBlobAsync(new ClientDataBlobRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Data = """{"theme":"dark","source":"stale"}""",
            DeviceId = "stale-device",
            UpdatedAt = serverUpdatedAt.AddMinutes(-10)
        });

        Assert.True(stale.Conflict);
        Assert.Equal(created.Record, stale.Record);
        Assert.Equal(created.Record, await store.GetBlobAsync(UserA, ItemA));

        clock.Advance(TimeSpan.FromSeconds(15));
        var equal = await store.UpsertBlobAsync(new ClientDataBlobRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Data = """{"theme":"cream"}""",
            UpdatedAt = serverUpdatedAt
        });
        Assert.False(equal.Conflict);
        Assert.Equal(2, equal.Record.Revision);
        Assert.Equal("""{"theme":"cream"}""", equal.Record.Data);

        clock.Advance(TimeSpan.FromSeconds(15));
        var newerUpdatedAt = clock.UtcNow;
        var newer = await store.UpsertBlobAsync(new ClientDataBlobRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Data = """{"theme":"night"}""",
            UpdatedAt = newerUpdatedAt
        });
        Assert.False(newer.Conflict);
        Assert.Equal(3, newer.Record.Revision);
        Assert.Equal(newerUpdatedAt, newer.Record.UpdatedAt);
    }

    [Fact]
    public async Task UpsertBlobAsync_IsolatesByUserAndItem()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        await store.UpsertBlobAsync(NewBlob(UserA, ItemA, """{"owner":"user-a-item-a"}"""));
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertBlobAsync(NewBlob(UserB, ItemA, """{"owner":"user-b-item-a"}"""));
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertBlobAsync(NewBlob(UserA, ItemB, """{"owner":"user-a-item-b"}"""));

        Assert.Equal("""{"owner":"user-a-item-a"}""", (await store.GetBlobAsync(UserA, ItemA))!.Data);
        Assert.Equal("""{"owner":"user-b-item-a"}""", (await store.GetBlobAsync(UserB, ItemA))!.Data);
        Assert.Equal("""{"owner":"user-a-item-b"}""", (await store.GetBlobAsync(UserA, ItemB))!.Data);
        Assert.Null(await store.GetBlobAsync(UserB, ItemB));

        var overwrite = await store.UpsertBlobAsync(NewBlob(UserB, ItemA, """{"owner":"user-b-updated"}"""));
        Assert.False(overwrite.Conflict);
        Assert.Equal(2, overwrite.Record.Revision);
        Assert.Equal("""{"owner":"user-a-item-a"}""", (await store.GetBlobAsync(UserA, ItemA))!.Data);
    }

    [Fact]
    public async Task UpsertBlobBatchAsync_AppliesValidEntriesAndReportsConflictsPerItem()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var serverUpdatedAt = clock.UtcNow;

        var existing = await store.UpsertBlobAsync(new ClientDataBlobRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Data = """{"version":"server"}""",
            UpdatedAt = serverUpdatedAt
        });
        clock.Advance(TimeSpan.FromMinutes(1));
        var batchTime = clock.UtcNow;

        var results = await store.UpsertBlobBatchAsync(new[]
        {
            new ClientDataBlobRecord
            {
                UserId = UserA,
                ItemId = ItemA,
                Data = """{"version":"stale"}""",
                UpdatedAt = serverUpdatedAt.AddMinutes(-5)
            },
            new ClientDataBlobRecord
            {
                UserId = UserA,
                ItemId = ItemB,
                Data = """{"version":"fresh"}""",
                UpdatedAt = batchTime
            },
            new ClientDataBlobRecord
            {
                UserId = UserB,
                ItemId = ItemA,
                Data = """{"version":"other-user"}""",
                UpdatedAt = batchTime
            }
        });

        Assert.Equal(3, results.Count);
        Assert.True(results[0].Conflict);
        Assert.Equal(existing.Record, results[0].Record);

        Assert.False(results[1].Conflict);
        Assert.Equal("""{"version":"fresh"}""", results[1].Record.Data);
        Assert.Equal(batchTime, results[1].Record.UpdatedAt);
        Assert.Equal(batchTime, results[1].Record.ServerUpdatedAt);
        Assert.Equal(1, results[1].Record.Revision);

        Assert.False(results[2].Conflict);
        Assert.Equal(UserB, results[2].Record.UserId);
        Assert.Equal("""{"version":"other-user"}""", results[2].Record.Data);

        Assert.Equal(existing.Record, await store.GetBlobAsync(UserA, ItemA));
        Assert.Equal(results[1].Record, await store.GetBlobAsync(UserA, ItemB));
        Assert.Equal(results[2].Record, await store.GetBlobAsync(UserB, ItemA));
        Assert.Null(await store.GetBlobAsync(UserB, ItemB));

        clock.Advance(TimeSpan.FromMinutes(1));
        var secondBatchTime = clock.UtcNow;
        var update = await store.UpsertBlobBatchAsync(new[]
        {
            new ClientDataBlobRecord
            {
                UserId = UserA,
                ItemId = ItemB,
                Data = """{"version":"fresh-2"}""",
                UpdatedAt = secondBatchTime
            }
        });
        Assert.False(Assert.Single(update).Conflict);
        Assert.Equal(2, update[0].Record.Revision);
        Assert.Equal(secondBatchTime, update[0].Record.ServerUpdatedAt);
        Assert.Equal("""{"version":"fresh-2"}""", (await store.GetBlobAsync(UserA, ItemB))!.Data);
    }

    [Fact]
    public async Task UpsertBlobBatchAsync_EmptyBatchReturnsEmpty()
    {
        using var db = new SqliteTestDatabase();
        var store = new SqliteAnnotationStore(db.DatabasePath);

        var results = await store.UpsertBlobBatchAsync(Array.Empty<ClientDataBlobRecord>());

        Assert.Empty(results);
        Assert.Null(await store.GetBlobAsync(UserA, ItemA));
    }

    [Fact]
    public async Task BlobsPersistAcrossStoreInstancesAndBackups()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var writer = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var saved = await writer.UpsertBlobAsync(NewBlob(UserA, ItemA, """{"persisted":true,"items":[1,2,3]}"""));

        var reader = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var record = await reader.GetBlobAsync(UserA, ItemA);
        Assert.Equal(saved.Record, record);

        var backupPath = Path.Combine(db.DirectoryPath, "backups", "blobs-copy.db");
        await writer.CreateBackupAsync(backupPath);
        var backupStore = new SqliteAnnotationStore(backupPath);
        Assert.Equal(saved.Record, await backupStore.GetBlobAsync(UserA, ItemA));
    }

    private static ClientDataBlobRecord NewBlob(Guid userId, string itemId, string data) => new()
    {
        UserId = userId,
        ItemId = itemId,
        Data = data,
        DeviceId = "device-1",
        UpdatedAt = DateTime.UtcNow
    };
}
