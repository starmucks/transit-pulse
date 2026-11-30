using Npgsql;
using TransitPulse.Domain;

namespace TransitPulse.Infrastructure.Anomalies;

/// <summary>
/// Writes <see cref="BunchingEvent"/> rows into <c>public.anomaly_events</c>. A repeated Kafka delivery after a
/// Processor restart must not create a second row (ADR-0014).
/// </summary>
/// <remarks>
/// Timescale hypertables require every unique key to include the partition time column, so the table key is
/// <c>(id, confirmed_at)</c>. The store takes a transaction advisory lock on the event id, deletes any prior row for
/// that id in a ±2 day window around the new <c>confirmed_at</c>, then inserts.
/// </remarks>
public sealed class AnomalyEventStore(NpgsqlDataSource dataSource)
{
    /// <summary>Inserts or replaces one bunching anomaly so only one row remains for its deterministic id.</summary>
    /// <param name="bunching">Event from <c>events.anomaly</c>.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    public async Task UpsertAsync(BunchingEvent bunching, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bunching);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var takeLock = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended($1::text, 0))",
            connection,
            transaction))
        {
            takeLock.Parameters.Add(new NpgsqlParameter { Value = bunching.Id });
            await takeLock.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var delete = new NpgsqlCommand(
            """
            DELETE FROM public.anomaly_events
            WHERE id = $1
              AND confirmed_at >= $2 - interval '2 days'
              AND confirmed_at <  $2 + interval '2 days'
            """,
            connection,
            transaction))
        {
            delete.Parameters.Add(new NpgsqlParameter { Value = bunching.Id });
            delete.Parameters.Add(new NpgsqlParameter { Value = bunching.ConfirmedAt });
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO public.anomaly_events (
                id, kind, feed_id, route_id, direction_id,
                follower_vehicle_id, leader_vehicle_id, follower_trip_id, leader_trip_id,
                follower_service_date, leader_service_date,
                started_at, confirmed_at, actual_headway_sec, scheduled_headway_sec)
            VALUES (
                $1, 'bunching', $2, $3, $4,
                $5, $6, $7, $8,
                $9, $10,
                $11, $12, $13, $14)
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.Id });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.FeedId });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.RouteId });
            insert.Parameters.Add(new NpgsqlParameter { Value = (short)bunching.DirectionId });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.FollowerVehicleId });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.LeaderVehicleId });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.FollowerTripId });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.LeaderTripId });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.FollowerServiceDate });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.LeaderServiceDate });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.StartedAt });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.ConfirmedAt });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.ActualHeadwaySec });
            insert.Parameters.Add(new NpgsqlParameter { Value = bunching.ScheduledHeadwaySec });
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
