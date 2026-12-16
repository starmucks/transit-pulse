using Npgsql;
using NpgsqlTypes;
using TransitPulse.Domain;

namespace TransitPulse.Infrastructure.Positions;

/// <summary>Writes thinned enriched positions into Timescale.</summary>
public interface IVehiclePositionStore
{
    /// <summary>Inserts each position; returns how many rows were newly written (conflicts count as zero).</summary>
    Task<int> InsertManyAsync(IReadOnlyList<EnrichedPosition> positions, CancellationToken cancellationToken);
}

/// <summary>
/// Batch-inserts thinned enriched positions into <c>public.vehicle_positions</c>. Repeats of the same primary key are
/// ignored so at-least-once Kafka delivery does not bloat the series (ADR-0015).
/// </summary>
public sealed class VehiclePositionStore(NpgsqlDataSource dataSource) : IVehiclePositionStore
{
    private const int RowsPerBatch = 512;

    /// <summary>
    /// Inserts each position; returns how many rows were newly written (conflicts count as zero).
    /// </summary>
    /// <param name="positions">Thinned points to persist; empty is a no-op.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    public async Task<int> InsertManyAsync(
        IReadOnlyList<EnrichedPosition> positions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(positions);
        if (positions.Count == 0)
        {
            return 0;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var written = 0;

        foreach (var chunk in positions.Chunk(RowsPerBatch))
        {
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO public.vehicle_positions (
                    feed_id, vehicle_id, observed_at, lon, lat, bearing, speed_mps,
                    route_id, trip_id, delay_sec, along_route_m)
                SELECT * FROM unnest($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
                ON CONFLICT (feed_id, vehicle_id, observed_at) DO NOTHING
                """,
                connection,
                transaction);

            foreach (var item in chunk)
            {
                ArgumentNullException.ThrowIfNull(item);
            }

            // Project the same ordered chunk into every column, including null values.
            AddColumn(NpgsqlDbType.Text, row => row.Position.FeedId);
            AddColumn(NpgsqlDbType.Text, row => row.Position.VehicleId);
            AddColumn(NpgsqlDbType.TimestampTz, row => row.Position.ObservedAt);
            AddColumn(NpgsqlDbType.Double, row => row.Position.Lon);
            AddColumn(NpgsqlDbType.Double, row => row.Position.Lat);
            AddColumn(NpgsqlDbType.Real, row => row.Position.Bearing);
            AddColumn(NpgsqlDbType.Real, row => row.Position.SpeedMps);
            AddColumn(NpgsqlDbType.Text, row => row.Schedule?.RouteId ?? row.Position.RouteId);
            AddColumn(NpgsqlDbType.Text, row => row.Schedule?.TripId ?? row.Position.TripId);
            AddColumn(NpgsqlDbType.Integer, row => row.DelaySec);
            AddColumn(NpgsqlDbType.Double, row => row.Schedule?.AlongRouteMetres);
            written += await insert.ExecuteNonQueryAsync(cancellationToken);

            void AddColumn<T>(NpgsqlDbType type, Func<EnrichedPosition, T> select) =>
                insert.Parameters.AddWithValue(NpgsqlDbType.Array | type, chunk.Select(select).ToArray());
        }

        await transaction.CommitAsync(cancellationToken);
        return written;
    }
}
