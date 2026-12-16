using Jellyfin.Plugin.Jellybris.Models;

namespace Jellyfin.Plugin.Jellybris.Services;

/// <summary>
/// Computes per-user reading statistics from persisted sessions and progress.
/// </summary>
public sealed class ReadingStatisticsService
{
    private readonly IReadingSessionStore _sessionStore;
    private readonly IReadingProgressStore _progressStore;
    private readonly Func<DateTime> _clock;

    /// <summary>
    /// Initializes a new instance of the <see cref="ReadingStatisticsService"/>
    /// class using the system UTC clock.
    /// </summary>
    /// <param name="sessionStore">Persistent reading session store.</param>
    /// <param name="progressStore">Persistent reading progress store.</param>
    public ReadingStatisticsService(
        IReadingSessionStore sessionStore,
        IReadingProgressStore progressStore)
        : this(sessionStore, progressStore, () => DateTime.UtcNow)
    {
    }

    internal ReadingStatisticsService(
        IReadingSessionStore sessionStore,
        IReadingProgressStore progressStore,
        Func<DateTime> clock)
    {
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(progressStore);
        ArgumentNullException.ThrowIfNull(clock);
        _sessionStore = sessionStore;
        _progressStore = progressStore;
        _clock = clock;
    }

    /// <summary>
    /// Gets the reading statistics for one user.
    /// </summary>
    /// <param name="userId">Owner user identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Aggregated reading statistics for that user.</returns>
    public async Task<ReadingStatisticsDto> GetStatisticsAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var sessions = await _sessionStore.ListSessionsAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        var booksFinished = await _progressStore.CountFinishedBooksAsync(userId, cancellationToken)
            .ConfigureAwait(false);
        return ReadingStatisticsCalculator.Compute(sessions, booksFinished, _clock());
    }
}
