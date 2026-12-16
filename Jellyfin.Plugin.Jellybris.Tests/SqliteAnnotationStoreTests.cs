using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class SqliteAnnotationStoreTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string ItemA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ItemB = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";

    [Fact]
    public async Task InitializeAsync_CreatesSchemaIndicesAndIsIdempotent()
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
            indexCommand.CommandText = "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'Annotations';";
            var indices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await indexCommand.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                indices.Add(reader.GetString(0));
            }

            Assert.Contains("IX_Annotations_UserId_ItemId", indices);
            Assert.Contains("IX_Annotations_UserId_UpdatedAt", indices);
            Assert.Contains("IX_Annotations_UpdatedAt", indices);
        }
    }

    [Fact]
    public async Task UpsertAsync_RoundTripsAllFieldsAndAssignsRevisionAndTimestamps()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var clientCreatedAt = clock.UtcNow.AddDays(-1);

        var saved = await store.UpsertAsync(new AnnotationRecord
        {
            Id = "ann-1",
            UserId = UserA,
            ItemId = ItemA,
            Kind = AnnotationKind.Note,
            Format = "epub",
            CfiStart = "epubcfi(/6/4!/4/2/1:0)",
            CfiEnd = "epubcfi(/6/4!/4/2/1:12)",
            Page = 7,
            Rects = new[] { 0.1, 0.2, 0.8, 0.3 },
            SelectedText = "selected",
            Note = "my note",
            Color = 0xFFFFEB3BL,
            CreatedAt = clientCreatedAt
        });

        Assert.Equal(1, saved.Revision);
        Assert.Equal(clientCreatedAt, saved.CreatedAt);
        Assert.Equal(clock.UtcNow, saved.UpdatedAt);
        Assert.Null(saved.DeletedAt);

        var loaded = await store.GetByIdAsync(UserA, "ann-1");
        Assert.NotNull(loaded);
        Assert.Equal(AnnotationKind.Note, loaded.Kind);
        Assert.Equal("epub", loaded.Format);
        Assert.Equal("epubcfi(/6/4!/4/2/1:0)", loaded.CfiStart);
        Assert.Equal("epubcfi(/6/4!/4/2/1:12)", loaded.CfiEnd);
        Assert.Equal(7, loaded.Page);
        Assert.Equal(new[] { 0.1, 0.2, 0.8, 0.3 }, loaded.Rects);
        Assert.Equal("selected", loaded.SelectedText);
        Assert.Equal("my note", loaded.Note);
        Assert.Equal(0xFFFFEB3BL, loaded.Color);
        Assert.Equal(clientCreatedAt, loaded.CreatedAt);

        clock.Advance(TimeSpan.FromMinutes(5));
        var updated = await store.UpsertAsync(loaded with
        {
            Kind = AnnotationKind.Highlight,
            Note = "edited",
            Page = 8
        });

        Assert.Equal(2, updated.Revision);
        Assert.Equal(clientCreatedAt, updated.CreatedAt);
        Assert.Equal(clock.UtcNow, updated.UpdatedAt);
        Assert.Equal(AnnotationKind.Highlight, updated.Kind);
        Assert.Equal("edited", updated.Note);
        Assert.Equal(8, updated.Page);
    }

    [Fact]
    public async Task UpsertAsync_IsolatesSameAnnotationIdBetweenUsers()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        var first = await store.UpsertAsync(NewRecord("shared-id", UserA, ItemA, "note-a"));
        var second = await store.UpsertAsync(NewRecord("shared-id", UserB, ItemA, "note-b"));

        Assert.Equal(1, first.Revision);
        Assert.Equal(1, second.Revision);
        Assert.Equal("note-a", (await store.GetByIdAsync(UserA, "shared-id"))!.Note);
        Assert.Equal("note-b", (await store.GetByIdAsync(UserB, "shared-id"))!.Note);
        Assert.Null(await store.GetByIdAsync(UserA, "missing"));
    }

    [Fact]
    public async Task ListAsync_FiltersByUserAndItemAndExcludesTombstonesByDefault()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        await store.UpsertAsync(NewRecord("a1", UserA, ItemA, "a1"));
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertAsync(NewRecord("a2", UserA, ItemA, "a2"));
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertAsync(NewRecord("b1", UserA, ItemB, "b1"));
        await store.UpsertAsync(NewRecord("other", UserB, ItemA, "other"));
        await store.SoftDeleteAsync(UserA, "a2");

        var itemA = await store.ListAsync(UserA, ItemA);
        Assert.Equal(new[] { "a1" }, itemA.Select(r => r.Id));

        var allUserA = await store.ListAsync(UserA);
        Assert.Equal(new[] { "a1", "b1" }, allUserA.Select(r => r.Id));

        var withDeleted = await store.ListAsync(UserA, ItemA, includeDeleted: true);
        Assert.Equal(new[] { "a1", "a2" }, withDeleted.Select(r => r.Id));
        Assert.NotNull(withDeleted.Single(r => r.Id == "a2").DeletedAt);
    }

    [Fact]
    public async Task GetChangesSinceAsync_ReturnsUpdatedRowsIncludingTombstonesAndFiltersByItem()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var cursor = clock.UtcNow;

        await store.UpsertAsync(NewRecord("a1", UserA, ItemA, "v1"));
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertAsync(NewRecord("b1", UserA, ItemB, "b1"));
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.UpsertAsync(NewRecord("a1", UserA, ItemA, "v2"));
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.SoftDeleteAsync(UserA, "b1");
        await store.UpsertAsync(NewRecord("other", UserB, ItemA, "other"));

        var changes = await store.GetChangesSinceAsync(UserA, cursor);
        Assert.Equal(new[] { "a1", "b1" }, changes.Select(r => r.Id));
        Assert.Equal("v2", changes[0].Note);
        Assert.NotNull(changes[1].DeletedAt);

        var itemAChanges = await store.GetChangesSinceAsync(UserA, cursor, ItemA);
        Assert.Equal(new[] { "a1" }, itemAChanges.Select(r => r.Id));

        var noChanges = await store.GetChangesSinceAsync(UserA, clock.UtcNow);
        Assert.Empty(noChanges);

        var everything = await store.GetChangesSinceAsync(UserA, null);
        Assert.Equal(2, everything.Count);
    }

    [Fact]
    public async Task SoftDeleteAsync_CreatesTombstoneIdempotently()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        Assert.Null(await store.SoftDeleteAsync(UserA, "missing"));

        await store.UpsertAsync(NewRecord("a1", UserA, ItemA, "note"));
        clock.Advance(TimeSpan.FromMinutes(1));
        var deleted = await store.SoftDeleteAsync(UserA, "a1");

        Assert.NotNull(deleted);
        Assert.Equal(2, deleted.Revision);
        Assert.Equal(clock.UtcNow, deleted.DeletedAt);
        Assert.Equal(clock.UtcNow, deleted.UpdatedAt);

        clock.Advance(TimeSpan.FromMinutes(1));
        var repeated = await store.SoftDeleteAsync(UserA, "a1");
        Assert.NotNull(repeated);
        Assert.Equal(2, repeated.Revision);
        Assert.Equal(deleted.DeletedAt, repeated.DeletedAt);

        var restored = await store.UpsertAsync(deleted with { DeletedAt = null, Note = "restored" });
        Assert.Equal(3, restored.Revision);
        Assert.Null(restored.DeletedAt);
        Assert.Equal("restored", restored.Note);
    }

    [Fact]
    public async Task UpsertManyAsync_WritesBatchWithSameTimestampAndIsolatesByUser()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        var saved = await store.UpsertManyAsync(
            UserA,
            new[]
            {
                NewRecord("batch-1", UserB, ItemA, "one"),
                NewRecord("batch-2", UserB, ItemB, "two")
            });

        Assert.Equal(2, saved.Count);
        Assert.All(saved, record =>
        {
            Assert.Equal(UserA, record.UserId);
            Assert.Equal(1, record.Revision);
            Assert.Equal(clock.UtcNow, record.UpdatedAt);
        });
        Assert.Empty(await store.ListAsync(UserB));
        Assert.Equal(2, (await store.ListAsync(UserA)).Count);
        Assert.Empty(await store.UpsertManyAsync(UserA, Array.Empty<AnnotationRecord>()));
    }

    [Fact]
    public async Task CreateBackupAsync_WritesConsistentReadableCopy()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        await store.UpsertAsync(NewRecord("a1", UserA, ItemA, "backed up"));

        var backupPath = Path.Combine(db.DirectoryPath, "backups", "copy.db");
        await store.CreateBackupAsync(backupPath);

        Assert.True(File.Exists(backupPath));
        var backupStore = new SqliteAnnotationStore(backupPath);
        Assert.True(await backupStore.CheckIntegrityAsync());
        var restored = await backupStore.ListAsync(UserA, ItemA);
        var record = Assert.Single(restored);
        Assert.Equal("backed up", record.Note);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.CreateBackupAsync(db.DatabasePath));
    }

    [Fact]
    public async Task DataPersistsAcrossStoreInstances()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var writer = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        await writer.UpsertAsync(NewRecord("persisted", UserA, ItemA, "still here"));

        var reader = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var record = await reader.GetByIdAsync(UserA, "persisted");

        Assert.NotNull(record);
        Assert.Equal("still here", record.Note);
        Assert.Equal(AnnotationKind.Highlight, record.Kind);
    }

    private static AnnotationRecord NewRecord(string id, Guid userId, string itemId, string note) => new()
    {
        Id = id,
        UserId = userId,
        ItemId = itemId,
        Kind = AnnotationKind.Highlight,
        Format = "pdf",
        CfiStart = string.Empty,
        CfiEnd = string.Empty,
        Page = 1,
        Rects = new[] { 0.1, 0.2, 0.3, 0.4 },
        SelectedText = "text",
        Note = note,
        Color = 0xFFFFEB3BL,
        CreatedAt = DateTime.UtcNow
    };
}
