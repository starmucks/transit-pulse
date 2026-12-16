using System.Diagnostics.Metrics;
using TransitPulse.Domain;

namespace TransitPulse.Processor;

/// <summary>
/// What the Processor did and how far behind it is. Lag in messages shows how much work has piled up; lag in time shows how
/// stale the output is, which is what the acceptance criterion of stage 2 is about.
/// </summary>
internal sealed class ProcessorMetrics
{
    /// <summary>Meter name; the host exports the meter named after the application.</summary>
    public const string MeterName = "TransitPulse.Processor";

    private static readonly KeyValuePair<string, object?>[] _verdictTags =
    [
        new("verdict", "accepted"),
        new("verdict", "out_of_order"),
        new("verdict", "impossible_jump"),
        new("verdict", "unreadable"),
    ];

    // In the order of TripResolution.
    private static readonly KeyValuePair<string, object?>[] _tripTags =
    [
        new("result", "found"),
        new("result", "no_descriptor"),
        new("result", "malformed"),
        new("result", "day_not_loaded"),
        new("result", "route_unknown"),
        new("result", "no_departure"),
        new("result", "ambiguous"),
        new("result", "no_schedule"),
    ];

    // In the order of RouteMatchStatus.
    private static readonly KeyValuePair<string, object?>[] _routeTags =
    [
        new("status", "on_route"),
        new("status", "off_route"),
        new("status", "no_shape"),
        new("status", "outside_window"),
    ];

    // In the order of StopEventKind.
    private static readonly KeyValuePair<string, object?>[] _stopEventTags =
    [
        new("kind", "arrival"),
        new("kind", "departure"),
        new("kind", "passed"),
    ];

    private static readonly KeyValuePair<string, object?> _back = new("direction", "back");
    private static readonly KeyValuePair<string, object?> _bunching = new("kind", "bunching");
    private static readonly KeyValuePair<string, object?> _forward = new("direction", "forward");

    // In the order of DelayCheckResult.
    private static readonly KeyValuePair<string, object?>[] _delayTags =
    [
        new("result", "compared"),
        new("result", "no_source_delay"),
        new("result", "no_scheduled_arrival"),
    ];

    private readonly Counter<long> _messages;
    private readonly Counter<long> _trips;
    private readonly Counter<long> _routes;
    private readonly Counter<long> _reanchors;
    private readonly Counter<long> _stopEvents;
    private readonly Counter<long> _anomalyEvents;
    private readonly Counter<long> _delayChecks;
    private readonly Histogram<double> _lagTime;
    private readonly Histogram<double> _routeOffset;
    private readonly Histogram<double> _delayDifference;
    private readonly Histogram<double> _bunchingRatio;
    private readonly long[] _totals = new long[_verdictTags.Length];
    private readonly long[] _tripTotals = new long[_tripTags.Length];
    private readonly long[] _routeTotals = new long[_routeTags.Length];
    private readonly long[] _stopEventTotals = new long[_stopEventTags.Length];
    private long _bunchingTotal;

    // Replaced as a whole by the loop, read by the exporter's thread.
    private Measurement<long>[] _lag = [];
    private long _bunchingPending;
    private long _eventTimePaused;
    private double _eventTimeSkewSeconds;
    private long _checkpointBytes;

    /// <summary>Creates the instruments.</summary>
    /// <param name="meterFactory">Source of the meter.</param>
    public ProcessorMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _messages = meter.CreateCounter<long>("transitpulse.processor.messages", "{message}", "Messages read, by verdict.");
        _trips = meter.CreateCounter<long>("transitpulse.processor.trips", "{position}", "Accepted positions of a feed with a schedule, by what the trip lookup found.");
        _lagTime = meter.CreateHistogram(
            "transitpulse.processor.lag_time",
            "s",
            "Time from a message being handed to the writer's client to it being read: includes the writer's batching.",
            null,
            // The default boundaries start at 5: "under 1 s", the stage's target, would fall into a single bucket.
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60, 300, 1800] });
        _routes = meter.CreateCounter<long>("transitpulse.processor.route", "{position}", "Positions with a found trip, by whether they lie on the trip's line.");

        // Steps back are what stop events must survive (ADR-0011); the simulation's count is to be checked on the live stream.
        _reanchors = meter.CreateCounter<long>("transitpulse.processor.reanchors", "{position}", "Vehicles placed anew on another pass of their trip's line, by direction.");
        _stopEvents = meter.CreateCounter<long>("transitpulse.processor.stop_events", "{event}", "Stop events found, by kind.");
        _anomalyEvents = meter.CreateCounter<long>(
            "transitpulse.processor.anomaly_events", "{event}", "Anomaly episodes confirmed, by kind.");
        _bunchingRatio = meter.CreateHistogram<double>(
            "transitpulse.processor.bunching_headway_ratio",
            "1",
            "Actual headway as a share of scheduled headway when a bunching episode is confirmed.",
            null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.10, 0.15, 0.20, 0.25] });
        _delayChecks = meter.CreateCounter<long>(
            "transitpulse.processor.delay_checks", "{arrival}", "Actual arrivals checked against the schedule and source delay.");
        _delayDifference = meter.CreateHistogram<double>(
            "transitpulse.processor.delay_difference",
            "s",
            "Calculated delay minus the source delay at the actual arrival.",
            null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [-300, -120, -60, -30, -10, 0, 10, 30, 60, 120, 300] });
        _routeOffset = meter.CreateHistogram(
            "transitpulse.processor.route_offset",
            "m",
            "Distance from a position to its trip's line, where it was searched.",
            null,
            // Dense around the off-route threshold, which is to be chosen from this distribution.
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [5, 10, 20, 30, 50, 75, 100, 200, 500, 1000] });
        meter.CreateObservableGauge("transitpulse.processor.lag", () => Volatile.Read(ref _lag), "{message}", "Messages in a partition not read yet.");
        meter.CreateObservableGauge(
            "transitpulse.processor.bunching_pending",
            () => Volatile.Read(ref _bunchingPending),
            "{observation}",
            "Bunching observations waiting for the process-wide event-time watermark.");
        meter.CreateObservableGauge(
            "transitpulse.processor.event_time_paused",
            () => Volatile.Read(ref _eventTimePaused),
            "{partition}",
            "Input partitions paused because their observed time leads the slowest assigned partition.");
        meter.CreateObservableGauge(
            "transitpulse.processor.event_time_skew",
            () => Volatile.Read(ref _eventTimeSkewSeconds),
            "s",
            "Lead of the newest assigned partition over the oldest, in observed event time.");
        meter.CreateObservableGauge(
            "transitpulse.processor.checkpoint_bytes",
            () => Volatile.Read(ref _checkpointBytes),
            "By",
            "Serialized Processor checkpoint size written to Redis at the last successful save.");
    }

    /// <summary>Counts one message. Called by the loop only.</summary>
    /// <param name="verdict">What was decided about it.</param>
    /// <param name="lagSeconds">How long ago the writer's client got it; <c>null</c> if the message has no time.</param>
    public void Message(MessageVerdict verdict, double? lagSeconds)
    {
        _totals[(int)verdict]++;
        _messages.Add(1, _verdictTags[(int)verdict]);
        if (lagSeconds is { } lag)
        {
            // Writer and reader clocks can differ slightly; a negative wait means no wait.
            _lagTime.Record(Math.Max(lag, 0));
        }
    }

    /// <summary>Counts one trip lookup. Called by the loop only.</summary>
    /// <param name="result">What it found.</param>
    public void Trip(TripResolution result)
    {
        _tripTotals[(int)result]++;
        _trips.Add(1, _tripTags[(int)result]);
    }

    /// <summary>Counts where a position was placed on its trip's line. Called by the loop only.</summary>
    /// <param name="match">The placement.</param>
    public void Route(RouteMatch match)
    {
        _routeTotals[(int)match.Status]++;
        _routes.Add(1, _routeTags[(int)match.Status]);
        if (match.Status != RouteMatchStatus.NoShape)
        {
            _routeOffset.Record(match.OffsetMetres);
        }

        if (match.Reanchored)
        {
            _reanchors.Add(1, match.ReanchoredByMetres < 0 ? _back : _forward);
        }
    }

    /// <summary>Counts one stop event found. Called by the loop only.</summary>
    /// <param name="kind">What the vehicle did at the stop.</param>
    public void StopEvent(StopEventKind kind)
    {
        _stopEventTotals[(int)kind]++;
        _stopEvents.Add(1, _stopEventTags[(int)kind]);
    }

    /// <summary>Counts an actual-arrival delay check and records its signed difference when both values existed.</summary>
    /// <param name="check">The check completed by the detector.</param>
    public void Delay(DelayCheck check)
    {
        _delayChecks.Add(1, _delayTags[(int)check.Result]);
        if (check is { Result: DelayCheckResult.Compared, CalculatedSec: { } calculated, SourceSec: { } source })
        {
            _delayDifference.Record((double)calculated - source);
        }
    }

    /// <summary>Counts one confirmed bunching episode and records its headway ratio.</summary>
    /// <param name="bunching">The episode.</param>
    public void Bunching(BunchingEvent bunching)
    {
        _bunchingTotal++;
        _anomalyEvents.Add(1, _bunching);
        _bunchingRatio.Record(bunching.HeadwayRatio);
    }

    /// <summary>Confirmed bunching episodes since the start. Called by the loop only.</summary>
    public long BunchingTotal => _bunchingTotal;

    /// <summary>Stop events of this kind since the start. Called by the loop only.</summary>
    /// <param name="kind">The kind.</param>
    public long Total(StopEventKind kind) => _stopEventTotals[(int)kind];

    /// <summary>Placements with this status since the start. Called by the loop only.</summary>
    /// <param name="status">The status.</param>
    public long Total(RouteMatchStatus status) => _routeTotals[(int)status];

    /// <summary>All placements since the start. Called by the loop only.</summary>
    public long RouteMatches => _routeTotals.Sum();

    /// <summary>Messages with this verdict since the start. Called by the loop only.</summary>
    /// <param name="verdict">The verdict.</param>
    public long Total(MessageVerdict verdict) => _totals[(int)verdict];

    /// <summary>Trip lookups with this result since the start. Called by the loop only.</summary>
    /// <param name="result">The result.</param>
    public long Total(TripResolution result) => _tripTotals[(int)result];

    /// <summary>All trip lookups since the start. Called by the loop only.</summary>
    public long TripLookups => _tripTotals.Sum();

    /// <summary>
    /// Publishes the current lag of the partitions this process has read from. Stays as it was while the loop is held up, and
    /// leaves out a partition with nothing read yet, so a backlog right after a restart does not show here at first.
    /// </summary>
    /// <param name="partitions">Partition number and unread messages.</param>
    public void SetLag(IEnumerable<(int Partition, long Lag)> partitions)
    {
        Measurement<long>[] lag = [.. partitions.Select(p => new Measurement<long>(p.Lag, new KeyValuePair<string, object?>("partition", p.Partition)))];
        Volatile.Write(ref _lag, lag);
    }

    /// <summary>Publishes event-time pacing and checkpoint size. Called by the loop only.</summary>
    public void SetEventTimeState(int pending, int pausedPartitions, double skewSeconds, long checkpointBytes)
    {
        Volatile.Write(ref _bunchingPending, pending);
        Volatile.Write(ref _eventTimePaused, pausedPartitions);
        Volatile.Write(ref _eventTimeSkewSeconds, skewSeconds);
        Volatile.Write(ref _checkpointBytes, checkpointBytes);
    }
}
