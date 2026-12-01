using Npgsql;

namespace TransitPulse.Infrastructure.Incidents;

/// <summary>
/// Upserts <see cref="IncidentRecord"/> rows into <c>public.incidents</c>. A repeated detector tick for the same
/// deterministic id must not create a second row (same pattern as stop/anomaly events).
/// </summary>
public sealed class IncidentStore(NpgsqlDataSource dataSource)
{
    /// <summary>Inserts or replaces one incident so only one row remains for its id in the time window.</summary>
    /// <param name="incident">Incident to persist.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    public async Task UpsertAsync(IncidentRecord incident, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(incident);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var takeLock = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended($1::text, 0))",
            connection,
            transaction))
        {
            takeLock.Parameters.Add(new NpgsqlParameter { Value = incident.Id });
            await takeLock.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var delete = new NpgsqlCommand(
            """
            DELETE FROM public.incidents
            WHERE id = $1
              AND started_at >= $2 - interval '2 days'
              AND started_at <  $2 + interval '2 days'
            """,
            connection,
            transaction))
        {
            delete.Parameters.Add(new NpgsqlParameter { Value = incident.Id });
            delete.Parameters.Add(new NpgsqlParameter { Value = incident.StartedAt });
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var insert = new NpgsqlCommand(
            """
            INSERT INTO public.incidents (
                id, feed_id, status, lon, lat, started_at, updated_at, title, summary, digitraffic_message_id,
                mean_delay_sec, route_ids)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)
            """,
            connection,
            transaction))
        {
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.Id });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.FeedId });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.Status });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.Lon });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.Lat });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.StartedAt });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.UpdatedAt });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.Title });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.Summary });
            insert.Parameters.Add(new NpgsqlParameter { Value = (object?)incident.DigitrafficMessageId ?? DBNull.Value });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.MeanDelaySec });
            insert.Parameters.Add(new NpgsqlParameter { Value = incident.RouteIds.ToArray() });
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
