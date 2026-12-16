using Jellyfin.Plugin.Jellybris.Services;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Jellybris.Tasks;

/// <summary>
/// Scheduled Jellyfin task that closes active Jellybris reading sessions whose
/// last activity is older than the configured inactivity timeout.
/// </summary>
public sealed class CloseInactiveReadingSessionsTask : IScheduledTask
{
    /// <summary>
    /// Stable scheduled task key.
    /// </summary>
    public const string TaskKey = "JellybrisCloseInactiveReadingSessions";

    private readonly IReadingSessionStore _store;
    private readonly ReadingSessionTimeoutProvider _timeoutProvider;
    private readonly ILogger<CloseInactiveReadingSessionsTask> _logger;

    /// <summary>
    /// Initializes a new instance of the
    /// <see cref="CloseInactiveReadingSessionsTask"/> class.
    /// </summary>
    /// <param name="store">Persistent reading session store.</param>
    /// <param name="timeoutProvider">Configured inactivity timeout provider.</param>
    /// <param name="logger">Logger.</param>
    public CloseInactiveReadingSessionsTask(
        IReadingSessionStore store,
        ReadingSessionTimeoutProvider timeoutProvider,
        ILogger<CloseInactiveReadingSessionsTask> logger)
    {
        _store = store;
        _timeoutProvider = timeoutProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Jellybris: close inactive reading sessions";

    /// <inheritdoc />
    public string Key => TaskKey;

    /// <inheritdoc />
    public string Description =>
        "Closes active Jellybris reading sessions that exceed the configured inactivity timeout.";

    /// <inheritdoc />
    public string Category => "Jellybris";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        progress?.Report(0d);
        var timeout = _timeoutProvider.GetInactiveTimeout();
        var closed = await _store.CloseInactiveSessionsAsync(timeout, cancellationToken)
            .ConfigureAwait(false);
        progress?.Report(100d);
        _logger.LogInformation(
            "Jellybris closed {ClosedCount} inactive reading sessions older than {TimeoutMinutes} minutes.",
            closed,
            timeout.TotalMinutes);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        yield return new TaskTriggerInfo
        {
            Type = TaskTriggerInfoType.IntervalTrigger,
            IntervalTicks = TimeSpan.FromMinutes(1).Ticks
        };
    }
}
