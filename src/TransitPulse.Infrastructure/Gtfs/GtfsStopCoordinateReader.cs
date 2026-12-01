using Npgsql;

namespace TransitPulse.Infrastructure.Gtfs;

/// <summary>Looks up a single stop's coordinates in the feed's active GTFS snapshot (alert stop matching).</summary>
public sealed class GtfsStopCoordinateReader(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Returns latitude/longitude for <paramref name="stopId"/> in the active snapshot of <paramref name="feedId"/>,
    /// or <see langword="null"/> when the feed/stop is missing or the stop has no coordinates.
    /// </summary>
    public async Task<(double Lat, double Lon)?> TryGetAsync(
        string feedId,
        string stopId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
        ArgumentException.ThrowIfNullOrWhiteSpace(stopId);

        await using var command = dataSource.CreateCommand(
            """
            SELECT s.lat, s.lon
            FROM gtfs.snapshot snap
            JOIN gtfs.stops s ON s.snapshot_id = snap.snapshot_id
            WHERE snap.feed_id = $1
              AND snap.is_active
              AND s.stop_id = $2
              AND s.lat IS NOT NULL
              AND s.lon IS NOT NULL
            LIMIT 1
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = feedId });
        command.Parameters.Add(new NpgsqlParameter { Value = stopId });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return (reader.GetDouble(0), reader.GetDouble(1));
    }
}
