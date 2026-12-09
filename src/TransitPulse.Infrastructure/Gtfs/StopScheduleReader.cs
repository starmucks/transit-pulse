using Npgsql;
using TransitPulse.Domain;

namespace TransitPulse.Infrastructure.Gtfs;

/// <summary>One upcoming arrival in the imported timetable, with its exact scheduled occurrence.</summary>
public sealed record ScheduledStopArrival(
    string TripId, DateOnly ServiceDate, int StopSequence, string RouteId, string RouteLabel,
    DateTimeOffset ArrivalAt, DateTimeOffset ImportedAt);

/// <summary>Reads scheduled arrivals at a stop from the active snapshot in a single SQL statement.</summary>
public sealed class StopScheduleReader(NpgsqlDataSource dataSource)
{
    // The parser accepts up to 999 service-day hours. Include overnight runs without assuming midnight cuts service.
    private const int MaxHours = 999;
    private const string Upcoming =
        """
        WITH active AS MATERIALIZED (
            SELECT snapshot_id, imported_at FROM gtfs.snapshot WHERE feed_id = $1 AND is_active
        ), days AS (
            SELECT * FROM unnest($3::date[], $4::timestamptz[], $5::int[], $6::int[])
                AS day(service_date, starts_at, earliest, latest)
        )
        SELECT calls.trip_id, d.service_date, calls.stop_sequence, t.route_id,
               COALESCE(NULLIF(r.short_name, ''), t.route_id) AS route_label,
               d.starts_at + calls.arrival_sec * interval '1 second' AS arrival_at, a.imported_at
        FROM active a
        CROSS JOIN days d
        JOIN gtfs.stop_times calls ON calls.snapshot_id = a.snapshot_id AND calls.stop_id = $2
            AND calls.arrival_sec >= d.earliest AND calls.arrival_sec < d.latest
        JOIN gtfs.trips t ON t.snapshot_id = a.snapshot_id AND t.trip_id = calls.trip_id
        JOIN gtfs.routes r ON r.snapshot_id = a.snapshot_id AND r.route_id = t.route_id
        LEFT JOIN gtfs.calendar_dates x ON x.snapshot_id = a.snapshot_id
            AND x.service_id = t.service_id AND x.date = d.service_date
        LEFT JOIN gtfs.calendar c ON c.snapshot_id = a.snapshot_id AND c.service_id = t.service_id
        WHERE COALESCE(x.added, d.service_date BETWEEN c.start_date AND c.end_date
            AND (c.days::int & (1 << (extract(isodow FROM d.service_date)::int - 1))) <> 0, false)
          AND NOT EXISTS (
              SELECT FROM public.stop_events e
              WHERE e.feed_id = $1 AND e.stop_id = $2 AND e.kind = 'arrival'
                AND e.at > $8 - interval '1 hour' AND e.at <= $8
                AND e.trip_id = calls.trip_id AND e.service_date = d.service_date
                AND e.stop_sequence = calls.stop_sequence
          )
        ORDER BY arrival_at, calls.trip_id, calls.stop_sequence
        LIMIT $7
        """;

    /// <summary>Finds one stop in the active timetable without depending on the live cache.</summary>
    public async Task<(double Latitude, double Longitude)?> FindStopAsync(
        string feedId, string stopId, CancellationToken cancellationToken)
    {
        await using var query = dataSource.CreateCommand(
            """
            SELECT s.lat, s.lon
            FROM gtfs.snapshot a
            JOIN gtfs.stops s ON s.snapshot_id = a.snapshot_id AND s.stop_id = $2
            WHERE a.feed_id = $1 AND a.is_active AND s.lat IS NOT NULL AND s.lon IS NOT NULL
            """);
        query.Parameters.Add(new NpgsqlParameter { Value = feedId });
        query.Parameters.Add(new NpgsqlParameter { Value = stopId });
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? (reader.GetDouble(0), reader.GetDouble(1)) : null;
    }

    /// <summary>Returns the next scheduled calls within the given time window.</summary>
    public async Task<IReadOnlyList<ScheduledStopArrival>> ListAsync(
        string feedId, string stopId, TimeZoneInfo zone, DateTimeOffset asOf, TimeSpan horizon, int limit,
        CancellationToken cancellationToken)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(asOf, zone).DateTime);
        var until = asOf + horizon;
        var lastDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(until, zone).DateTime);
        var dates = Enumerable.Range(0, lastDay.DayNumber - day.DayNumber + (MaxHours / 24) + 2)
            .Select(offset => day.AddDays(offset - (MaxHours / 24) - 1))
            .ToArray();
        var starts = dates.Select(date => ScheduleDeviation.ScheduledAt(date, 0, zone)).ToArray();

        await using var query = dataSource.CreateCommand(Upcoming);
        query.Parameters.Add(new NpgsqlParameter { Value = feedId });
        query.Parameters.Add(new NpgsqlParameter { Value = stopId });
        query.Parameters.Add(new NpgsqlParameter { Value = dates });
        query.Parameters.Add(new NpgsqlParameter { Value = starts });
        query.Parameters.Add(new NpgsqlParameter { Value = starts.Select(start => (int)Math.Ceiling((asOf - start).TotalSeconds)).ToArray() });
        query.Parameters.Add(new NpgsqlParameter { Value = starts.Select(start => (int)Math.Ceiling((until - start).TotalSeconds)).ToArray() });
        query.Parameters.Add(new NpgsqlParameter { Value = limit });
        query.Parameters.Add(new NpgsqlParameter { Value = asOf.ToUniversalTime() });
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        var arrivals = new List<ScheduledStopArrival>();
        while (await reader.ReadAsync(cancellationToken))
        {
            arrivals.Add(new ScheduledStopArrival(reader.GetString(0), reader.GetFieldValue<DateOnly>(1),
                reader.GetInt32(2), reader.GetString(3), reader.GetString(4),
                reader.GetFieldValue<DateTimeOffset>(5), reader.GetFieldValue<DateTimeOffset>(6)));
        }

        return arrivals;
    }
}
