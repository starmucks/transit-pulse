using System.Diagnostics.Metrics;

namespace TransitPulse.Worker;

/// <summary>Counters and lag for the anomaly-event sink (stage 5.1).</summary>
internal sealed class AnomalyEventSinkMetrics
{
    /// <summary>Meter name; the host exports the meter named after the application.</summary>
    public const string MeterName = PositionSinkMetrics.MeterName;

    private readonly Counter<long> _written;
    private readonly Counter<long> _errors;
    private readonly Histogram<double> _lagTime;

    /// <summary>Creates the instruments.</summary>
    public AnomalyEventSinkMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _written = meter.CreateCounter<long>(
            "transitpulse.worker.anomaly_events_written", "{event}", "Anomaly events upserted into Timescale.");
        _errors = meter.CreateCounter<long>(
            "transitpulse.worker.anomaly_events_errors", "{error}", "Failed anomaly upserts (excluding poison JSON).");
        _lagTime = meter.CreateHistogram(
            "transitpulse.worker.anomaly_events_lag_time",
            "s",
            "Time from the Kafka message timestamp to sink consume.",
            null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60, 300] });
    }

    /// <summary>Records one successful upsert.</summary>
    public void Written() => _written.Add(1);

    /// <summary>Records a failed upsert that may be retried after a restart.</summary>
    public void Error() => _errors.Add(1);

    /// <summary>Records consumer lag when the broker stamped the message.</summary>
    public void Lag(double? lagSeconds)
    {
        if (lagSeconds is { } seconds and >= 0)
        {
            _lagTime.Record(seconds);
        }
    }
}
