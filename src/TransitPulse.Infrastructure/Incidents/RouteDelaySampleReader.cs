using Npgsql;
using TransitPulse.Domain;

namespace TransitPulse.Infrastructure.Incidents;

/// <summary>Reads warm <c>vehicle_positions</c> samples and same-hour baselines for the corridor detector.</summary>
public sealed class RouteDelaySampleReader(NpgsqlDataSource dataSource)
{
    /// <summary>Loads recent positions that carry a delay between <paramref name="windowStart"/> and <paramref name="windowEnd"/>.</summary>
    /// <param name="windowStart">Inclusive start of the window.</param>
    /// <param name="windowEnd">Exclusive end of the window.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public async Task<IReadOnlyList<RouteDelayObservation>> ReadWindowAsync(
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT feed_id, route_id, vehicle_id, lon, lat, delay_sec, observed_at
            FROM public.vehicle_positions
            WHERE observed_at >= $1
              AND observed_at < $2
              AND delay_sec IS NOT NULL
              AND route_id IS NOT NULL
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { Value = windowStart });
        command.Parameters.Add(new NpgsqlParameter { Value = windowEnd });

        var samples = new List<RouteDelayObservation>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            samples.Add(new RouteDelayObservation(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetDouble(3),
                reader.GetDouble(4),
                reader.GetInt32(5),
                reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return samples;
    }

    /// <summary>
    /// Historical delay statistics per feed and route for the UTC hour of the detector tick.
    /// </summary>
    /// <param name="windowStart">Exclusive history cutoff at the start of the detection window.</param>
    /// <param name="windowEnd">Tick time used to select the UTC hour and anchor the lookback.</param>
    /// <param name="lookbackDays">Days of history to consider.</param>
    /// <param name="cancellationToken">Stops the query.</param>
    public async Task<IReadOnlyList<RouteDelayBaseline>> ReadBaselinesAsync(
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        int lookbackDays,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT feed_id, route_id,
                   avg(delay_sec)::double precision,
                   coalesce(stddev_samp(delay_sec), 0)::double precision,
                   count(*)::int
            FROM public.vehicle_positions
            WHERE observed_at >= $1
              AND observed_at < $2
              AND delay_sec IS NOT NULL
              AND route_id IS NOT NULL
              AND extract(hour from observed_at at time zone 'UTC') = extract(hour from $3::timestamptz at time zone 'UTC')
            GROUP BY feed_id, route_id
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter { Value = windowEnd.UtcDateTime - TimeSpan.FromDays(lookbackDays) });
        command.Parameters.Add(new NpgsqlParameter { Value = windowStart.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter { Value = windowEnd.UtcDateTime });

        var baselines = new List<RouteDelayBaseline>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            baselines.Add(new RouteDelayBaseline(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetDouble(2),
                reader.GetDouble(3),
                reader.GetInt32(4)));
        }

        return baselines;
    }
}
