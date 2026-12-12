using System.Diagnostics;
using System.Diagnostics.Metrics;
using Npgsql;
using TransitPulse.Domain;

namespace TransitPulse.Infrastructure.StopEvents;

/// <summary>
/// Writes <see cref="VehicleStopEvent"/> rows into <c>public.stop_events</c>. A repeated Kafka delivery after a
/// Processor restart must not create a second row (ADR-0014).
/// </summary>
/// <remarks>
/// Timescale hypertables require every unique key to include the partition time column, so the table key is
/// <c>(id, at)</c>. The store takes a transaction advisory lock on the event id, deletes any prior row for that id
/// in a ±2 day window around the new <c>at</c> (chunk-pruned), then inserts — one row per id even under concurrent
/// writers. Repeats older than the compression window are not expected from Kafka (topic retention is shorter).
/// </remarks>
public sealed class StopEventStore(NpgsqlDataSource dataSource)
{
    /// <summary>Meter containing the stop-event write timings.</summary>
    public const string MeterName = "TransitPulse.Infrastructure.StopEvents";

    private readonly Histogram<double>? _operationDuration;

    /// <summary>Creates a stop-event store with write telemetry.</summary>
    /// <param name="dataSource">Source of PostgreSQL connections.</param>
    /// <param name="meterFactory">Factory that owns the store's metric instruments.</param>
    public StopEventStore(NpgsqlDataSource dataSource, IMeterFactory meterFactory)
        : this(dataSource)
    {
        _operationDuration = meterFactory.Create(MeterName).CreateHistogram(
            "transitpulse.stop_events.write_duration",
            "s",
            "Time spent in each successful stop-event write operation.",
            null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2, 5] });
    }

    /// <summary>Inserts or replaces one stop event so only one row remains for its deterministic id.</summary>
    /// <param name="stopEvent">Event from <c>events.stop</c>.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    public async Task UpsertAsync(VehicleStopEvent stopEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stopEvent);
        await UpsertManyAsync([stopEvent], cancellationToken);
    }

    /// <summary>Writes a group atomically. Repeated IDs retain their input order.</summary>
    /// <param name="events">Events in delivery order. An empty group performs no database work.</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    public async Task UpsertManyAsync(IReadOnlyList<VehicleStopEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            return;
        }

        var upsertStartedAt = Stopwatch.GetTimestamp();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        RecordDuration("open_connection", upsertStartedAt);

        var startedAt = Stopwatch.GetTimestamp();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        RecordDuration("begin_transaction", startedAt);

        // Take locks in a consistent order across writers. OrderBy is stable for repeated IDs.
        foreach (var item in events.OrderBy(e => e.Id, StringComparer.Ordinal))
        {
            await WriteAsync(connection, transaction, item, cancellationToken);
        }

        startedAt = Stopwatch.GetTimestamp();
        await transaction.CommitAsync(cancellationToken);
        RecordDuration("commit", startedAt);
        RecordDuration(events.Count == 1 ? "upsert" : "batch_upsert", upsertStartedAt);
    }

    private async Task WriteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        VehicleStopEvent stopEvent, CancellationToken cancellationToken)
    {
        long startedAt;
        // Serialize writers for this id: without it two concurrent delete+insert pairs can both miss and insert.
        await using (var takeLock = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended($1::text, 0))",
            connection,
            transaction))
        {
            takeLock.Parameters.Add(new NpgsqlParameter { Value = stopEvent.Id });
            startedAt = Stopwatch.GetTimestamp();
            await takeLock.ExecuteNonQueryAsync(cancellationToken);
            RecordDuration("advisory_lock", startedAt);
        }

        // Bound the delete by time so Timescale can prune chunks; event ids already embed the service day.
        await using (var delete = new NpgsqlCommand(
            """
            DELETE FROM public.stop_events
            WHERE id = $1
              AND at >= $2 - interval '2 days'
              AND at <  $2 + interval '2 days'
            """,
            connection,
            transaction))
        {
            delete.Parameters.Add(new NpgsqlParameter { Value = stopEvent.Id });
            delete.Parameters.Add(new NpgsqlParameter { Value = stopEvent.At });
            startedAt = Stopwatch.GetTimestamp();
            await delete.ExecuteNonQueryAsync(cancellationToken);
            RecordDuration("delete", startedAt);
        }

        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO public.stop_events (
                id, feed_id, vehicle_id, trip_id, route_id, direction_id, service_date,
                stop_id, stop_sequence, kind, at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.Id });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.FeedId });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.VehicleId });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.TripId });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.RouteId });
            insert.Parameters.Add(new NpgsqlParameter { Value = (short)stopEvent.DirectionId });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.ServiceDate });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.StopId });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.StopSequence });
            insert.Parameters.Add(new NpgsqlParameter { Value = KindName(stopEvent.Kind) });
            insert.Parameters.Add(new NpgsqlParameter { Value = stopEvent.At });
            startedAt = Stopwatch.GetTimestamp();
            await insert.ExecuteNonQueryAsync(cancellationToken);
            RecordDuration("insert", startedAt);
        }
    }

    private void RecordDuration(string operation, long startedAt) =>
        _operationDuration?.Record(Stopwatch.GetElapsedTime(startedAt).TotalSeconds, new KeyValuePair<string, object?>("operation", operation));

    private static string KindName(StopEventKind kind) => kind switch
    {
        StopEventKind.Arrival => "arrival",
        StopEventKind.Departure => "departure",
        StopEventKind.Passed => "passed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown stop event kind."),
    };
}
