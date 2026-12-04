using Npgsql;
using NpgsqlTypes;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Infrastructure.Incidents;

/// <summary>Reads <c>public.incidents</c> for the map and operator panel (stage 5.6).</summary>
/// <param name="dataSource">Database that already has the incidents hypertable.</param>
public sealed class IncidentReader(NpgsqlDataSource dataSource) : IIncidentReader
{
    private const string ListActive =
        """
        WITH latest AS (
            SELECT DISTINCT ON (route_ids, CASE WHEN cardinality(route_ids) = 0 THEN id END)
                   id, feed_id, status, lon, lat, started_at, updated_at, title, summary,
                   digitraffic_message_id, mean_delay_sec, route_ids
            FROM public.incidents
            WHERE feed_id = $1 AND started_at >= $2 AND updated_at >= $3
            ORDER BY route_ids, CASE WHEN cardinality(route_ids) = 0 THEN id END,
                     updated_at DESC, started_at DESC, id
        )
        SELECT id, feed_id, status, lon, lat, started_at, updated_at,
               COALESCE(title, ''), COALESCE(summary, ''), digitraffic_message_id,
               mean_delay_sec, route_ids
        FROM latest
        WHERE status <> 'resolved'
          AND lon IS NOT NULL
          AND lat IS NOT NULL
          AND ($5 IS NULL OR (lon BETWEEN $5 AND $6 AND lat BETWEEN $7 AND $8))
        ORDER BY updated_at DESC, started_at DESC, id
        LIMIT $4
        """;

    /// <inheritdoc />
    public async Task<IReadOnlyList<IncidentRecord>> ListActiveAsync(
        string feedId,
        DateTimeOffset startedSince,
        DateTimeOffset updatedSince,
        GeoBoundingBox? bbox,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        if (bbox is { IsWellFormed: false })
        {
            throw new ArgumentException("Bounding box must be finite with west < east and south < north.", nameof(bbox));
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ListActive, connection);
        command.Parameters.Add(new NpgsqlParameter { Value = feedId });
        command.Parameters.Add(new NpgsqlParameter { Value = startedSince.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter { Value = updatedSince.UtcDateTime });
        command.Parameters.Add(new NpgsqlParameter { Value = limit });
        command.Parameters.Add(new NpgsqlParameter<double?> { NpgsqlDbType = NpgsqlDbType.Double, TypedValue = bbox?.West });
        command.Parameters.Add(new NpgsqlParameter<double?> { NpgsqlDbType = NpgsqlDbType.Double, TypedValue = bbox?.East });
        command.Parameters.Add(new NpgsqlParameter<double?> { NpgsqlDbType = NpgsqlDbType.Double, TypedValue = bbox?.South });
        command.Parameters.Add(new NpgsqlParameter<double?> { NpgsqlDbType = NpgsqlDbType.Double, TypedValue = bbox?.North });

        var rows = new List<IncidentRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new IncidentRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetDouble(3),
                reader.GetDouble(4),
                reader.GetFieldValue<DateTimeOffset>(5),
                reader.GetFieldValue<DateTimeOffset>(6),
                reader.GetString(7),
                reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.GetDouble(10),
                reader.GetFieldValue<string[]>(11)));
        }

        return rows;
    }
}
