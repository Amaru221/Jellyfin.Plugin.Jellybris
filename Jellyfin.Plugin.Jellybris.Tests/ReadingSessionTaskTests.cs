using Jellyfin.Plugin.Jellybris.Configuration;
using Jellyfin.Plugin.Jellybris.Models;
using Jellyfin.Plugin.Jellybris.Services;
using Jellyfin.Plugin.Jellybris.Tasks;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.Jellybris.Tests;

public sealed class ReadingSessionTaskTests
{
    private static readonly Guid UserA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private const string ItemA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
    private const string ItemB = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";

    [Fact]
    public void PluginConfiguration_InactiveTimeoutDefaultsToThirtyMinutes()
    {
        var configuration = new PluginConfiguration();

        Assert.Equal(30, configuration.InactiveSessionTimeoutMinutes);
        Assert.Equal(TimeSpan.FromMinutes(30), configuration.GetInactiveSessionTimeout());
    }

    [Fact]
    public void PluginConfiguration_InactiveTimeoutIsConfigurableAndClamped()
    {
        var configuration = new PluginConfiguration { InactiveSessionTimeoutMinutes = 5 };
        Assert.Equal(TimeSpan.FromMinutes(5), configuration.GetInactiveSessionTimeout());

        configuration.InactiveSessionTimeoutMinutes = 0;
        Assert.Equal(TimeSpan.FromMinutes(30), configuration.GetInactiveSessionTimeout());

        configuration.InactiveSessionTimeoutMinutes = -10;
        Assert.Equal(TimeSpan.FromMinutes(30), configuration.GetInactiveSessionTimeout());

        configuration.InactiveSessionTimeoutMinutes =
            PluginConfiguration.MaxInactiveSessionTimeoutMinutes + 100;
        Assert.Equal(
            TimeSpan.FromMinutes(PluginConfiguration.MaxInactiveSessionTimeoutMinutes),
            configuration.GetInactiveSessionTimeout());

        configuration.InactiveSessionTimeoutMinutes = 1;
        Assert.Equal(TimeSpan.FromMinutes(1), configuration.GetInactiveSessionTimeout());
    }

    [Fact]
    public void TimeoutProvider_UsesConfigurationOrDefault()
    {
        var configured = new ReadingSessionTimeoutProvider(
            () => new PluginConfiguration { InactiveSessionTimeoutMinutes = 12 });
        Assert.Equal(TimeSpan.FromMinutes(12), configured.GetInactiveTimeout());

        var missing = new ReadingSessionTimeoutProvider(() => null);
        Assert.Equal(TimeSpan.FromMinutes(30), missing.GetInactiveTimeout());
    }

    [Fact]
    public void ScheduledTask_HasMetadataAndDefaultIntervalTrigger()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var provider = new ReadingSessionTimeoutProvider(() => new PluginConfiguration());
        var task = new CloseInactiveReadingSessionsTask(
            store,
            provider,
            NullLogger<CloseInactiveReadingSessionsTask>.Instance);

        Assert.False(string.IsNullOrWhiteSpace(task.Name));
        Assert.Equal(CloseInactiveReadingSessionsTask.TaskKey, task.Key);
        Assert.False(string.IsNullOrWhiteSpace(task.Description));
        Assert.Equal("Jellybris", task.Category);

        var trigger = Assert.Single(task.GetDefaultTriggers());
        Assert.Equal(TaskTriggerInfoType.IntervalTrigger, trigger.Type);
        Assert.Equal(TimeSpan.FromMinutes(1).Ticks, trigger.IntervalTicks);
    }

    [Fact]
    public async Task ScheduledTask_ClosesInactiveSessionsUsingConfiguredTimeout()
    {
        using var db = new SqliteTestDatabase();
        var clock = new TestClock();
        var store = new SqliteAnnotationStore(db.DatabasePath, clock.Now);
        var provider = new ReadingSessionTimeoutProvider(
            () => new PluginConfiguration { InactiveSessionTimeoutMinutes = 15 });
        var task = new CloseInactiveReadingSessionsTask(
            store,
            provider,
            NullLogger<CloseInactiveReadingSessionsTask>.Instance);
        var progress = new RecordingProgress();

        var first = await store.StartSessionAsync(UserA, ItemA, "device-a");
        clock.Advance(TimeSpan.FromMinutes(10));
        await store.HeartbeatSessionAsync(UserA, first.Id);
        clock.Advance(TimeSpan.FromMinutes(10));
        var second = await store.StartSessionAsync(UserA, ItemB, "device-b");
        clock.Advance(TimeSpan.FromMinutes(6));

        await task.ExecuteAsync(progress, CancellationToken.None);

        var closedFirst = await store.GetSessionAsync(UserA, first.Id);
        Assert.NotNull(closedFirst);
        Assert.Equal(ReadingSessionStatus.TimedOut, closedFirst.Status);
        Assert.Equal(600, closedFirst.DurationSeconds);

        var activeSecond = await store.GetSessionAsync(UserA, second.Id);
        Assert.NotNull(activeSecond);
        Assert.Equal(ReadingSessionStatus.Active, activeSecond.Status);
        Assert.Null(activeSecond.EndedAt);

        Assert.Equal(2, progress.Values.Count);
        Assert.Equal(0d, progress.Values[0]);
        Assert.Equal(100d, progress.Values[1]);

        clock.Advance(TimeSpan.FromMinutes(10));
        await task.ExecuteAsync(progress, CancellationToken.None);
        var closedSecond = await store.GetSessionAsync(UserA, second.Id);
        Assert.Equal(ReadingSessionStatus.TimedOut, closedSecond!.Status);
    }

    private sealed class RecordingProgress : IProgress<double>
    {
        public List<double> Values { get; } = new();

        public void Report(double value) => Values.Add(value);
    }
}
