using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.Jellybris.Tests;

internal sealed class TestClock
{
    public DateTime UtcNow { get; set; } = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

    public DateTime Now() => UtcNow;

    public void Advance(TimeSpan delta) => UtcNow = UtcNow.Add(delta);
}

internal sealed class SqliteTestDatabase : IDisposable
{
    public SqliteTestDatabase()
    {
        DirectoryPath = Path.Combine(
            Path.GetTempPath(),
            "jellybris-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DirectoryPath);
        DatabasePath = Path.Combine(DirectoryPath, "annotations.db");
    }

    public string DirectoryPath { get; }

    public string DatabasePath { get; }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(DirectoryPath, true);
        }
        catch (IOException)
        {
            // Best-effort cleanup in temp tests.
        }
    }
}
