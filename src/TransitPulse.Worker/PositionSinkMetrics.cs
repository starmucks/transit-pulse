using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace TransitPulse.Worker;

/// <summary>Counters, lag and operation timings for the position sink.</summary>
internal sealed class PositionSinkMetrics
{
    /// <summary>Meter name; the host exports the meter named after the application.</summary>
    public const string MeterName = "TransitPulse.Worker";

    private readonly TimeProvider _clock;
    private long _lastFailure = long.MinValue;
    private readonly Counter<long> _written;
    private readonly Counter<long> _thinned;
    private readonly Counter<long> _postgresErrors;
    private readonly Counter<long> _redisErrors;
    private readonly Histogram<double> _lagTime;
    private readonly Histogram<double> _operationDuration;
    private readonly Histogram<long> _flushBatchSize;

    /// <summary>Creates the instruments.</summary>
    public PositionSinkMetrics(IMeterFactory meterFactory, TimeProvider clock)
    {
        _clock = clock;
        var meter = meterFactory.Create(MeterName);
        meter.CreateObservableGauge("transitpulse.worker.positions_recent_write_failure", RecentWriteFailure,
            description: "One for 30 seconds after a Redis or Timescale position write failure.");
        _written = meter.CreateCounter<long>(
            "transitpulse.worker.positions_written", "{position}", "Thinned positions written to Timescale.");
        _thinned = meter.CreateCounter<long>(
            "transitpulse.worker.positions_thinned", "{position}", "Enriched positions skipped by the 10 s thinner.");
        _postgresErrors = meter.CreateCounter<long>(
            "transitpulse.worker.positions_postgres_errors", "{error}", "Failed Timescale batch writes.");
        _redisErrors = meter.CreateCounter<long>(
            "transitpulse.worker.positions_redis_errors", "{error}", "Failed Redis GEO batch writes.");
        _lagTime = meter.CreateHistogram(
            "transitpulse.worker.positions_lag_time",
            "s",
            "Time from the Kafka message timestamp to sink consume.",
            null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60, 300] });
        _operationDuration = meter.CreateHistogram(
            "transitpulse.worker.positions_operation_duration",
            "s",
            "Time spent in a successful Redis flush, Timescale flush or Kafka offset commit.",
            null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2, 5] });
        _flushBatchSize = meter.CreateHistogram(
            "transitpulse.worker.positions_flush_batch_size",
            "{position}",
            "Positions passed to the store in a successful flush.",
            null,
            new InstrumentAdvice<long> { HistogramBucketBoundaries = [1, 10, 25, 50, 100, 250, 500, 1000, 2500] });
    }

    /// <summary>Records how many rows Timescale accepted in a flush.</summary>
    public void Written(int count)
    {
        if (count > 0)
        {
            _written.Add(count);
        }
    }

    /// <summary>Records one position skipped by thinning.</summary>
    public void Thinned() => _thinned.Add(1);

    /// <summary>Records a Postgres flush failure.</summary>
    public void PostgresError() => RecordFailure(_postgresErrors);

    /// <summary>Records a Redis flush failure.</summary>
    public void RedisError() => RecordFailure(_redisErrors);

    private void RecordFailure(Counter<long> errors)
    {
        Volatile.Write(ref _lastFailure, _clock.GetTimestamp());
        errors.Add(1);
    }

    private int RecentWriteFailure()
    {
        var last = Volatile.Read(ref _lastFailure);
        return last != long.MinValue && _clock.GetElapsedTime(last) < TimeSpan.FromSeconds(30) ? 1 : 0;
    }

    /// <summary>Records the duration and input size of a successful storage flush.</summary>
    public void Flushed(string operation, int count, long startedAt)
    {
        var tag = new KeyValuePair<string, object?>("operation", operation);
        _operationDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalSeconds, tag);
        _flushBatchSize.Record(count, tag);
    }

    /// <summary>Records a successful offset commit, including offset aggregation.</summary>
    public void Committed(long startedAt) =>
        _operationDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalSeconds, new KeyValuePair<string, object?>("operation", "kafka_commit"));

    /// <summary>Records consumer lag when the broker stamped the message.</summary>
    public void Lag(double? lagSeconds)
    {
        if (lagSeconds is { } seconds and >= 0)
        {
            _lagTime.Record(seconds);
        }
    }
}
