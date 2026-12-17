using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ReadingSessionStoreTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid UserB = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string ItemA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ItemB = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";

    [Fact]
    public async Task InitializeAsync_CreatesV4SchemaWithSessionIndices()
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
            Assert.Equal(5, SqliteAnnotationStore.CurrentSchemaVersion);
        }

        await using (var indexCommand = connection.CreateCommand())
        {
            indexCommand.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'index' AND tbl_name = 'ReadingSessions';";
            var indices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using var reader = await indexCommand.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                indices.Add(reader.GetString(0));
            }

            Assert.Contains("IX_ReadingSessions_UserId_ItemId", indices);
            Assert.Contains("IX_ReadingSessions_UserId_StartedAt", indices);
            Assert.Contains("IX_ReadingSessions_Status_LastActivityAt", indices);
        }
    }

    [Fact]
    public async Task InitializeAsync_MigratesV3DatabaseAndPreservesBlobs()
    {
        using var db = new SqliteTestDatabase();
        await using (var connection = new SqliteConnection($"Data Source={db.DatabasePath}"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE ClientDataBlobs (
                    UserId TEXT NOT NULL,
                    ItemId TEXT NOT NULL,
                    Data TEXT NOT NULL,
                    DeviceId TEXT NOT NULL DEFAULT '',
                    UpdatedAt TEXT NOT NULL,
                    ServerUpdatedAt TEXT NOT NULL,
                    Revision INTEGER NOT NULL,
                    PRIMARY KEY (UserId, ItemId)
                );
                INSERT INTO ClientDataBlobs (
                    UserId, ItemId, Data, DeviceId, UpdatedAt, ServerUpdatedAt, Revision
                ) VALUES (
                    '11111111-1111-1111-1111-111111111111',
                    'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa',
                    '{"legacy":true}', 'device-a',
                    '2026-12-16T10:00:00.0000000Z',
                    '2026-12-16T10:00:00.0000000Z', 1
                );
                PRAGMA user_version = 3;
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
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'ReadingSessions';";
            Assert.Equal(1, Convert.ToInt32(await tableCommand.ExecuteScalarAsync()));
        }

        var blob = await store.GetBlobAsync(UserA, ItemA);
        Assert.NotNull(blob);
        Assert.Equal("""{"legacy":true}""", blob.Data);

        var session = await store.StartSessionAsync(UserA, ItemA, "device-a");
        Assert.Equal(ReadingSessionStatus.Active, session.Status);
        Assert.NotNull(await store.GetSessionAsync(UserA, session.Id));
        Assert.NotNull(await store.GetBlobAsync(UserA, ItemA));
    }

    [Fact]
    public async Task StartSessionAsync_CreatesActiveSessionWithServerMetadata()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        var session = await store.StartSessionAsync(UserA, $" {ItemA} ", " device-a ");

        Assert.NotEqual(Guid.Empty, session.Id);
        Assert.Equal(UserA, session.UserId);
        Assert.Equal(ItemA, session.ItemId);
        Assert.Equal(" device-a ", session.DeviceId);
        Assert.Equal(clock.UtcNow, session.StartedAt);
        Assert.Equal(clock.UtcNow, session.LastActivityAt);
        Assert.Null(session.EndedAt);
        Assert.Equal(0, session.DurationSeconds);
        Assert.Equal(ReadingSessionStatus.Active, session.Status);

        var loaded = await store.GetSessionAsync(UserA, session.Id);
        Assert.Equal(session, loaded);
        Assert.Null(await store.GetSessionAsync(UserB, session.Id));

        var second = await store.StartSessionAsync(UserA, ItemB, string.Empty);
        Assert.NotEqual(session.Id, second.Id);
        Assert.Equal(ItemB, second.ItemId);
        Assert.Equal(string.Empty, second.DeviceId);
        Assert.Equal(session, await store.GetSessionAsync(UserA, session.Id));
    }

    [Fact]
    public async Task HeartbeatSessionAsync_UpdatesLastActivityAndRejectsClosedSessions()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var started = await store.StartSessionAsync(UserA, ItemA, "device-a");

        clock.Advance(TimeSpan.FromMinutes(5));
        var beatTime = clock.UtcNow;
        var heartbeat = await store.HeartbeatSessionAsync(UserA, started.Id);

        Assert.Equal(ReadingSessionUpdateOutcome.Updated, heartbeat.Outcome);
        Assert.NotNull(heartbeat.Record);
        Assert.Equal(started.StartedAt, heartbeat.Record.StartedAt);
        Assert.Equal(beatTime, heartbeat.Record.LastActivityAt);
        Assert.Null(heartbeat.Record.EndedAt);
        Assert.Equal(0, heartbeat.Record.DurationSeconds);
        Assert.Equal(ReadingSessionStatus.Active, heartbeat.Record.Status);
        Assert.Equal(heartbeat.Record, await store.GetSessionAsync(UserA, started.Id));

        clock.Advance(TimeSpan.FromMinutes(5));
        var endTime = clock.UtcNow;
        var ended = await store.EndSessionAsync(UserA, started.Id);

        Assert.Equal(ReadingSessionUpdateOutcome.Updated, ended.Outcome);
        Assert.NotNull(ended.Record);
        Assert.Equal(ReadingSessionStatus.Ended, ended.Record.Status);
        Assert.Equal(endTime, ended.Record.EndedAt);
        Assert.Equal(endTime, ended.Record.LastActivityAt);
        Assert.Equal(600, ended.Record.DurationSeconds);

        clock.Advance(TimeSpan.FromMinutes(1));
        var lateBeat = await store.HeartbeatSessionAsync(UserA, started.Id);
        Assert.Equal(ReadingSessionUpdateOutcome.AlreadyClosed, lateBeat.Outcome);
        Assert.Equal(ended.Record, lateBeat.Record);

        var lateEnd = await store.EndSessionAsync(UserA, started.Id);
        Assert.Equal(ReadingSessionUpdateOutcome.AlreadyClosed, lateEnd.Outcome);
        Assert.Equal(ended.Record, lateEnd.Record);

        var unknown = await store.HeartbeatSessionAsync(UserA, Guid.NewGuid());
        Assert.Equal(ReadingSessionUpdateOutcome.NotFound, unknown.Outcome);
        Assert.Null(unknown.Record);

        var otherUser = await store.HeartbeatSessionAsync(UserB, started.Id);
        Assert.Equal(ReadingSessionUpdateOutcome.NotFound, otherUser.Outcome);
        Assert.Null(otherUser.Record);
        var otherUserEnd = await store.EndSessionAsync(UserB, started.Id);
        Assert.Equal(ReadingSessionUpdateOutcome.NotFound, otherUserEnd.Outcome);
        Assert.Equal(ended.Record, await store.GetSessionAsync(UserA, started.Id));
    }

    [Fact]
    public async Task CloseInactiveSessionsAsync_ClosesOnlyExpiredActiveSessionsAtLastActivity()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);

        var first = await store.StartSessionAsync(UserA, ItemA, "device-a");
        clock.Advance(TimeSpan.FromMinutes(10));
        var firstLastActivity = clock.UtcNow;
        await store.HeartbeatSessionAsync(UserA, first.Id);

        clock.Advance(TimeSpan.FromMinutes(10));
        var second = await store.StartSessionAsync(UserA, ItemB, "device-b");

        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(1, await store.CloseInactiveSessionsAsync(TimeSpan.FromMinutes(15)));

        var closedFirst = await store.GetSessionAsync(UserA, first.Id);
        Assert.NotNull(closedFirst);
        Assert.Equal(ReadingSessionStatus.TimedOut, closedFirst.Status);
        Assert.Equal(firstLastActivity, closedFirst.LastActivityAt);
        Assert.Equal(firstLastActivity, closedFirst.EndedAt);
        Assert.Equal(600, closedFirst.DurationSeconds);

        var stillActive = await store.GetSessionAsync(UserA, second.Id);
        Assert.NotNull(stillActive);
        Assert.Equal(ReadingSessionStatus.Active, stillActive.Status);
        Assert.Null(stillActive.EndedAt);
        Assert.Equal(0, stillActive.DurationSeconds);

        Assert.Equal(0, await store.CloseInactiveSessionsAsync(TimeSpan.FromMinutes(15)));

        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(1, await store.CloseInactiveSessionsAsync(TimeSpan.FromMinutes(15)));

        var closedSecond = await store.GetSessionAsync(UserA, second.Id);
        Assert.NotNull(closedSecond);
        Assert.Equal(ReadingSessionStatus.TimedOut, closedSecond.Status);
        Assert.Equal(second.StartedAt, closedSecond.EndedAt);
        Assert.Equal(0, closedSecond.DurationSeconds);

        clock.Advance(TimeSpan.FromMinutes(1));
        var ended = await store.StartSessionAsync(UserA, ItemA, "device-a");
        clock.Advance(TimeSpan.FromMinutes(1));
        await store.EndSessionAsync(UserA, ended.Id);
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await store.CloseInactiveSessionsAsync(TimeSpan.FromMinutes(15)));
        Assert.Equal(
            ReadingSessionStatus.Ended,
            (await store.GetSessionAsync(UserA, ended.Id))!.Status);

        var timedOutHeartbeat = await store.HeartbeatSessionAsync(UserA, first.Id);
        Assert.Equal(ReadingSessionUpdateOutcome.AlreadyClosed, timedOutHeartbeat.Outcome);
        Assert.Equal(ReadingSessionStatus.TimedOut, timedOutHeartbeat.Record!.Status);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.CloseInactiveSessionsAsync(TimeSpan.Zero));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.CloseInactiveSessionsAsync(TimeSpan.FromMinutes(-1)));
    }

    [Fact]
    public async Task SessionsPersistAcrossStoreInstancesAndBackups()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var writer = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var session = await writer.StartSessionAsync(UserA, ItemA, "device-a");
        clock.Advance(TimeSpan.FromMinutes(3));
        await writer.HeartbeatSessionAsync(UserA, session.Id);

        var reader = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var loaded = await reader.GetSessionAsync(UserA, session.Id);
        Assert.NotNull(loaded);
        Assert.Equal(session.StartedAt, loaded.StartedAt);
        Assert.Equal(clock.UtcNow, loaded.LastActivityAt);
        Assert.Equal(ReadingSessionStatus.Active, loaded.Status);

        var backupPath = Path.Combine(db.DirectoryPath, "backups", "sessions-copy.db");
        await writer.CreateBackupAsync(backupPath);
        var backupStore = new SqliteAnnotationStore(backupPath);
        var restored = await backupStore.GetSessionAsync(UserA, session.Id);
        Assert.Equal(loaded, restored);
    }
}
