using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ReadingProgressStoreTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string ItemA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ItemB = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";

    [Fact]
    public async Task InitializeAsync_CreatesCurrentSchemaWithProgressIndices()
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
            Assert.Equal(
                SqliteAnnotationStore.CurrentSchemaVersion,
                Convert.ToInt32(await versionCommand.ExecuteScalarAsync()));
        }

        await using (var indexCommand = connection.CreateCommand())
        {
            indexCommand.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'ReadingProgress';";
            var indices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await indexCommand.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                indices.Add(reader.GetString(0));
            }

            Assert.Contains("IX_ReadingProgress_UserId_ItemId", indices);
            Assert.Contains("IX_ReadingProgress_UserId_UpdatedAt", indices);
            Assert.Contains("IX_ReadingProgress_UpdatedAt", indices);
        }
    }

    [Fact]
    public async Task InitializeAsync_MigratesV1DatabaseAndPreservesAnnotations()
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
                CREATE INDEX IX_Annotations_UserId_ItemId ON Annotations (UserId, ItemId);
                CREATE INDEX IX_Annotations_UserId_UpdatedAt ON Annotations (UserId, UpdatedAt);
                CREATE INDEX IX_Annotations_UpdatedAt ON Annotations (UpdatedAt);
                INSERT INTO Annotations (
                    Id, UserId, ItemId, Kind, Format, CfiStart, CfiEnd, Page, Rects,
                    SelectedText, Note, Color, CreatedAt, UpdatedAt, DeletedAt, Revision
                ) VALUES (
                    'legacy-1', '11111111-1111-1111-1111-111111111111',
                    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa', 'highlight', 'epub',
                    'epubcfi(/6/4!/4/2/1:0)', 'epubcfi(/6/4!/4/2/1:10)', 3, '[0.1,0.2,0.8,0.3]',
                    'text', 'legacy note', 4294912563,
                    '2026-12-16T10:00:00.0000000Z', '2026-12-16T10:00:00.0000000Z', NULL, 1
                );
                PRAGMA user_version = 1;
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
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'ReadingProgress';";
            Assert.Equal(1, Convert.ToInt32(await tableCommand.ExecuteScalarAsync()));
        }

        var legacy = await store.GetByIdAsync(UserA, "legacy-1");
        Assert.NotNull(legacy);
        Assert.Equal("legacy note", legacy.Note);
        Assert.Equal(3, legacy.Page);

        var progress = await store.UpsertProgressAsync(NewProgress(UserA, ItemA));
        Assert.False(progress.Conflict);
        Assert.Equal(1, progress.Record.Revision);
        Assert.NotNull(await store.GetProgressAsync(UserA, ItemA));
        Assert.NotNull(await store.GetByIdAsync(UserA, "legacy-1"));
    }

    [Fact]
    public async Task UpsertProgressAsync_RoundTripsAllThreeTiersAndMetadata()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var clientLastReadAt = clock.UtcNow.AddMinutes(-15);

        var first = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = $" {ItemA} ",
            Percentage = 42.5,
            Position = "epubcfi(/6/14!/4/2/8/1:5)",
            IsFinished = false,
            CurrentPage = 12,
            TotalPages = 40,
            ChapterIndex = 3,
            ChapterTitle = "Chapter Four",
            PageInChapter = 2,
            TotalPagesInChapter = 9,
            DeviceId = "device-a",
            LastReadAt = clientLastReadAt
        });

        Assert.False(first.Conflict);
        var saved = first.Record;
        Assert.Equal(1, saved.Revision);
        Assert.Equal(ItemA, saved.ItemId);
        Assert.Equal(clientLastReadAt, saved.LastReadAt);
        Assert.Equal(clock.UtcNow, saved.UpdatedAt);

        var loaded = await store.GetProgressAsync(UserA, ItemA);
        Assert.NotNull(loaded);
        Assert.Equal(UserA, loaded.UserId);
        Assert.Equal(ItemA, loaded.ItemId);
        Assert.Equal(42.5, loaded.Percentage);
        Assert.Equal("epubcfi(/6/14!/4/2/8/1:5)", loaded.Position);
        Assert.False(loaded.IsFinished);
        Assert.Equal(12, loaded.CurrentPage);
        Assert.Equal(40, loaded.TotalPages);
        Assert.Equal(3, loaded.ChapterIndex);
        Assert.Equal("Chapter Four", loaded.ChapterTitle);
        Assert.Equal(2, loaded.PageInChapter);
        Assert.Equal(9, loaded.TotalPagesInChapter);
        Assert.Equal("device-a", loaded.DeviceId);
        Assert.Equal(clientLastReadAt, loaded.LastReadAt);
        Assert.Equal(clock.UtcNow, loaded.UpdatedAt);
        Assert.Equal(1, loaded.Revision);

        clock.Advance(TimeSpan.FromMinutes(5));
        var nextLastReadAt = clock.UtcNow;
        var second = await store.UpsertProgressAsync(loaded with
        {
            Percentage = 100,
            Position = "epubcfi(/6/20!/4/2/1:0)",
            IsFinished = true,
            CurrentPage = 40,
            TotalPages = 40,
            ChapterIndex = 9,
            ChapterTitle = "Epilogue",
            PageInChapter = 4,
            TotalPagesInChapter = 4,
            DeviceId = "device-b",
            LastReadAt = nextLastReadAt
        });

        Assert.False(second.Conflict);
        Assert.Equal(2, second.Record.Revision);
        Assert.Equal(clock.UtcNow, second.Record.UpdatedAt);
        Assert.Equal(nextLastReadAt, second.Record.LastReadAt);
        Assert.True(second.Record.IsFinished);
        Assert.Equal("Epilogue", second.Record.ChapterTitle);
        Assert.Equal("device-b", second.Record.DeviceId);

        var reloaded = await store.GetProgressAsync(UserA, ItemA);
        Assert.Equal(second.Record, reloaded);
    }

    [Fact]
    public async Task UpsertProgressAsync_UsesServerClockWhenLastReadAtOmitted()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        var saved = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 5,
            LastReadAt = default
        });

        Assert.False(saved.Conflict);
        Assert.Equal(clock.UtcNow, saved.Record.LastReadAt);
        Assert.Equal(clock.UtcNow, saved.Record.UpdatedAt);
    }

    [Fact]
    public async Task UpsertProgressAsync_ConflictsOnStaleLastReadAtWithoutOverwriting()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var latestLastReadAt = clock.UtcNow;

        var created = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 60,
            Position = "cfi-new",
            ChapterIndex = 5,
            ChapterTitle = "Server Chapter",
            DeviceId = "server-device",
            LastReadAt = latestLastReadAt
        });
        clock.Advance(TimeSpan.FromMinutes(1));

        var staleTimestamp = latestLastReadAt.AddMinutes(-10);
        var stale = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 10,
            Position = "cfi-stale",
            ChapterIndex = 1,
            ChapterTitle = "Stale Chapter",
            DeviceId = "stale-device",
            LastReadAt = staleTimestamp
        });

        Assert.True(stale.Conflict);
        Assert.Equal(created.Record, stale.Record);
        Assert.Equal("cfi-new", stale.Record.Position);
        Assert.Equal(1, stale.Record.Revision);
        Assert.Equal(created.Record, await store.GetProgressAsync(UserA, ItemA));
    }

    [Fact]
    public async Task UpsertProgressAsync_AcceptsEqualOrNewerLastReadAt()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var lastReadAt = clock.UtcNow;

        var created = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 20,
            LastReadAt = lastReadAt
        });

        clock.Advance(TimeSpan.FromSeconds(30));
        var equal = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 30,
            LastReadAt = lastReadAt
        });
        Assert.False(equal.Conflict);
        Assert.Equal(2, equal.Record.Revision);
        Assert.Equal(30, equal.Record.Percentage);

        clock.Advance(TimeSpan.FromSeconds(30));
        var newerLastReadAt = clock.UtcNow;
        var newer = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 40,
            LastReadAt = newerLastReadAt
        });
        Assert.False(newer.Conflict);
        Assert.Equal(3, newer.Record.Revision);
        Assert.Equal(newerLastReadAt, newer.Record.LastReadAt);
        Assert.True(newer.Record.UpdatedAt > created.Record.UpdatedAt);
    }

    [Fact]
    public async Task UpsertProgressAsync_IsolatesByUserAndItem()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 11,
            LastReadAt = clock.UtcNow
        });
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserB,
            ItemId = ItemA,
            Percentage = 22,
            LastReadAt = clock.UtcNow
        });
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemB,
            Percentage = 33,
            LastReadAt = clock.UtcNow
        });

        Assert.Equal(11, (await store.GetProgressAsync(UserA, ItemA))!.Percentage);
        Assert.Equal(22, (await store.GetProgressAsync(UserB, ItemA))!.Percentage);
        Assert.Equal(33, (await store.GetProgressAsync(UserA, ItemB))!.Percentage);
        Assert.Null(await store.GetProgressAsync(UserB, ItemB));

        var userBOverwrite = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserB,
            ItemId = ItemA,
            Percentage = 44,
            LastReadAt = clock.UtcNow
        });
        Assert.False(userBOverwrite.Conflict);
        Assert.Equal(2, userBOverwrite.Record.Revision);
        Assert.Equal(11, (await store.GetProgressAsync(UserA, ItemA))!.Percentage);
    }

    [Fact]
    public async Task UpsertProgressBatchAsync_AppliesValidEntriesAndReportsConflictsPerItem()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var serverLastReadAt = clock.UtcNow;

        var existing = await store.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 60,
            Position = "server-cfi",
            LastReadAt = serverLastReadAt
        });
        clock.Advance(TimeSpan.FromMinutes(1));

        var batchTime = clock.UtcNow;
        var results = await store.UpsertProgressBatchAsync(new[]
        {
            new ReadingProgressRecord
            {
                UserId = UserA,
                ItemId = ItemA,
                Percentage = 10,
                Position = "stale-cfi",
                LastReadAt = serverLastReadAt.AddMinutes(-5)
            },
            new ReadingProgressRecord
            {
                UserId = UserA,
                ItemId = ItemB,
                Percentage = 25,
                Position = "fresh-cfi",
                LastReadAt = batchTime
            },
            new ReadingProgressRecord
            {
                UserId = UserB,
                ItemId = ItemA,
                Percentage = 80,
                Position = "other-user-cfi",
                LastReadAt = batchTime
            }
        });

        Assert.Equal(3, results.Count);

        Assert.True(results[0].Conflict);
        Assert.Equal(existing.Record, results[0].Record);
        Assert.Equal(1, results[0].Record.Revision);
        Assert.Equal(60, results[0].Record.Percentage);
        Assert.Equal("server-cfi", results[0].Record.Position);

        Assert.False(results[1].Conflict);
        Assert.Equal(25, results[1].Record.Percentage);
        Assert.Equal("fresh-cfi", results[1].Record.Position);
        Assert.Equal(batchTime, results[1].Record.LastReadAt);
        Assert.Equal(batchTime, results[1].Record.UpdatedAt);
        Assert.Equal(1, results[1].Record.Revision);

        Assert.False(results[2].Conflict);
        Assert.Equal(UserB, results[2].Record.UserId);
        Assert.Equal(80, results[2].Record.Percentage);
        Assert.Equal(batchTime, results[2].Record.UpdatedAt);
        Assert.Equal(1, results[2].Record.Revision);

        var storedA = await store.GetProgressAsync(UserA, ItemA);
        Assert.Equal(existing.Record, storedA);
        Assert.Equal(results[1].Record, await store.GetProgressAsync(UserA, ItemB));
        Assert.Equal(results[2].Record, await store.GetProgressAsync(UserB, ItemA));
        Assert.Null(await store.GetProgressAsync(UserB, ItemB));

        clock.Advance(TimeSpan.FromMinutes(1));
        var secondBatchTime = clock.UtcNow;
        var update = await store.UpsertProgressBatchAsync(new[]
        {
            new ReadingProgressRecord
            {
                UserId = UserA,
                ItemId = ItemB,
                Percentage = 75,
                LastReadAt = secondBatchTime
            }
        });
        Assert.False(Assert.Single(update).Conflict);
        Assert.Equal(2, update[0].Record.Revision);
        Assert.Equal(secondBatchTime, update[0].Record.UpdatedAt);
        Assert.Equal(75, (await store.GetProgressAsync(UserA, ItemB))!.Percentage);
    }

    [Fact]
    public async Task UpsertProgressBatchAsync_EmptyBatchReturnsEmpty()
    {
        using var db = new SqliteTestDatabase();
        var store = new SqliteAnnotationStore(db.DatabasePath);

        var results = await store.UpsertProgressBatchAsync(Array.Empty<ReadingProgressRecord>());

        Assert.Empty(results);
        Assert.Null(await store.GetProgressAsync(UserA, ItemA));
    }

    [Fact]
    public async Task ProgressPersistsAcrossStoreInstancesAndBackups()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var writer = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        await writer.UpsertProgressAsync(new ReadingProgressRecord
        {
            UserId = UserA,
            ItemId = ItemA,
            Percentage = 75,
            Position = "persisted-cfi",
            IsFinished = true,
            CurrentPage = 30,
            TotalPages = 40,
            ChapterIndex = 8,
            ChapterTitle = "Persisted",
            PageInChapter = 3,
            TotalPagesInChapter = 5,
            DeviceId = "writer-device",
            LastReadAt = clock.UtcNow
        });

        var reader = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var record = await reader.GetProgressAsync(UserA, ItemA);
        Assert.NotNull(record);
        Assert.Equal(75, record.Percentage);
        Assert.Equal("persisted-cfi", record.Position);
        Assert.Equal("Persisted", record.ChapterTitle);
        Assert.Equal(30, record.CurrentPage);

        var backupPath = Path.Combine(db.DirectoryPath, "backups", "progress-copy.db");
        await writer.CreateBackupAsync(backupPath);
        var backupStore = new SqliteAnnotationStore(backupPath);
        var restored = await backupStore.GetProgressAsync(UserA, ItemA);
        Assert.Equal(record, restored);
    }

    private static ReadingProgressRecord NewProgress(Guid userId, string itemId) => new()
    {
        UserId = userId,
        ItemId = itemId,
        Percentage = 12.5,
        Position = "epubcfi(/6/4!/4/2/1:0)",
        IsFinished = false,
        CurrentPage = 2,
        TotalPages = 20,
        ChapterIndex = 1,
        ChapterTitle = "Chapter Two",
        PageInChapter = 1,
        TotalPagesInChapter = 5,
        DeviceId = "device-1",
        LastReadAt = new DateTime(2026, 12, 16, 9, 30, 0, DateTimeKind.Utc)
    };
}
