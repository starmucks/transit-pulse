using Microsoft.Extensions.Options;
using TransitPulse.Infrastructure.Gtfs;

namespace TransitPulse.Processor.Schedule;

/// <summary>
/// Keeps <see cref="CurrentTripSchedule"/> up to date for every configured feed: today ± 1 in that feed's time zone,
/// read again when the day or the active snapshot changes. Yesterday holds the night's trips of the previous service day,
/// and tomorrow lets the change of day go unnoticed for up to one interval without any position falling outside the schedule.
/// </summary>
/// <remarks>
/// A failed read never stops the stream: the old schedule stays, or positions go on as "no schedule" until a read succeeds.
/// </remarks>
internal sealed partial class TripScheduleRefresher(
    TripScheduleReader reader,
    CurrentTripSchedule schedule,
    IOptions<TripScheduleOptions> options,
    TimeProvider timeProvider,
    ILogger<TripScheduleRefresher> logger) : BackgroundService
{
    private readonly TripScheduleOptions _options = options.Value;
    private readonly FeedRefreshState[] _feeds = options.Value.ResolvedFeeds()
        .Select(feed => new FeedRefreshState(feed.FeedId, TimeZoneInfo.FindSystemTimeZoneById(feed.TimeZone)))
        .ToArray();

    // Completed when the first pass over every feed ends, whatever each outcome.
    private readonly TaskCompletionSource _firstRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    /// <remarks>
    /// Waits for the first read, at most <see cref="TripScheduleOptions.StartupWait"/>: hosted services start one after
    /// another, so the loop that starts next does not spend its first messages without a schedule, yet a slow database
    /// delays the stream by no more than that. A read still running goes on in the background.
    /// </remarks>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await base.StartAsync(cancellationToken);
        try
        {
            await _firstRead.Task.WaitAsync(_options.StartupWait, timeProvider, cancellationToken);
        }
        catch (TimeoutException)
        {
            LogStillReading(string.Join(", ", _feeds.Select(feed => feed.FeedId)), _options.StartupWait);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RefreshAsync(stoppingToken);
        }
        finally
        {
            _firstRead.TrySetResult();
        }

        using var timer = new PeriodicTimer(_options.RefreshInterval, timeProvider);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RefreshAsync(stoppingToken);
        }
    }

    /// <summary>One pass: refreshes every configured feed. Failures are logged, never thrown.</summary>
    /// <param name="cancellationToken">Stops a read; this alone ends the method with an exception.</param>
    internal async Task RefreshAsync(CancellationToken cancellationToken)
    {
        foreach (var feed in _feeds)
        {
            await RefreshFeedAsync(feed, cancellationToken);
        }
    }

    private async Task RefreshFeedAsync(FeedRefreshState feed, CancellationToken cancellationToken)
    {
        try
        {
            var today = Today(feed.TimeZone);
            var active = await reader.ActiveSnapshotAsync(feed.FeedId, cancellationToken);
            if (active is null)
            {
                LogNoSnapshot(feed.FeedId);
            }
            else if (active != feed.LoadedSnapshot || today != feed.LoadedToday)
            {
                await LoadAsync(feed, today, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Database away, or the Worker has not created the schema yet: the next tick tries again.
            LogFailed(ex, feed.FeedId);
        }
    }

    private async Task LoadAsync(FeedRefreshState feed, DateOnly today, CancellationToken cancellationToken)
    {
        var start = timeProvider.GetTimestamp();
        var loaded = await reader.ReadAsync(feed.FeedId, [today.AddDays(-1), today, today.AddDays(1)], cancellationToken);
        if (loaded is null)
        {
            LogNoSnapshot(feed.FeedId);
            return;
        }

        schedule.Replace(feed.FeedId, loaded.Schedule);
        feed.LoadedSnapshot = loaded.SnapshotId;
        feed.LoadedToday = today;
        var elapsed = timeProvider.GetElapsedTime(start);
        LogLoaded(feed.FeedId, loaded.SnapshotId, today, loaded.Schedule.RunCount, elapsed);
    }

    private DateOnly Today(TimeZoneInfo timeZone) => _options.ServiceDate
        ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), timeZone).DateTime);

    [LoggerMessage(Level = LogLevel.Information, Message = "Schedule of {Feed}: snapshot {Snapshot}, {Today} ± 1 day, {Runs} runs, read in {Elapsed}")]
    private partial void LogLoaded(string feed, int snapshot, DateOnly today, int runs, TimeSpan elapsed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No active snapshot of {Feed} yet: positions go on without a trip")]
    private partial void LogNoSnapshot(string feed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Schedule of {Feed} still being read after {Wait}: positions start without a trip")]
    private partial void LogStillReading(string feed, TimeSpan wait);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the schedule of {Feed}; will try again")]
    private partial void LogFailed(Exception exception, string feed);

    private sealed class FeedRefreshState(string feedId, TimeZoneInfo timeZone)
    {
        public string FeedId { get; } = feedId;
        public TimeZoneInfo TimeZone { get; } = timeZone;
        public int? LoadedSnapshot { get; set; }
        public DateOnly? LoadedToday { get; set; }
    }
}
