using Npgsql;
using NpgsqlTypes;

namespace TransitPulse.Infrastructure.Eta;

/// <summary>Values available when an ETA was produced for a scheduled arrival.</summary>
public sealed record EtaPredictionRecord(
    DateTimeOffset DecisionAt, string ArrivalId, string StopId, string FeedId, string ModelVersion,
    double ModelEtaSeconds, double? ScheduleEtaSeconds, double? OfficialEtaSeconds, DateTimeOffset? OfficialReceivedAt);

/// <summary>One comparison on matching predictions and observed arrivals.</summary>
public sealed record EtaErrorPair(long Samples, double? ModelMaeSeconds, double? BaselineMaeSeconds);

/// <summary>ETA coverage and error by feed and model version for the requested decision window.</summary>
public sealed record EtaQuality(
    string FeedId, string ModelVersion, long Predictions, long Matched,
    double? ModelMaeSeconds, EtaErrorPair Schedule, EtaErrorPair Official, long ScheduleDistinctArrivals)
{
    /// <summary>Whether the model underperforms the schedule baseline on at least 30 common arrivals.</summary>
    public bool Degraded => ScheduleDistinctArrivals >= 30 && Schedule.ModelMaeSeconds > Schedule.BaselineMaeSeconds;
}

/// <summary>Stores issued forecasts and compares them with subsequently observed Processor arrivals.</summary>
public interface IEtaPredictionStore
{
    /// <summary>Records a forecast once, returning the model ETA of the first accepted write.</summary>
    Task<double> RecordAsync(EtaPredictionRecord prediction, CancellationToken cancellationToken);

    /// <summary>Reads comparisons for the preceding hour of decisions, with arrivals visible through the cutoff.</summary>
    Task<IReadOnlyList<EtaQuality>> ReadQualityAsync(DateTimeOffset asOf, CancellationToken cancellationToken);
}

/// <summary>Timescale-backed ETA predictions joined to the current stop event version.</summary>
public sealed class EtaPredictionStore(NpgsqlDataSource dataSource) : IEtaPredictionStore
{
    /// <inheritdoc />
    public async Task<double> RecordAsync(EtaPredictionRecord prediction, CancellationToken cancellationToken)
    {
        await using var insert = dataSource.CreateCommand(
            """
            INSERT INTO public.eta_predictions
                (decision_at, arrival_id, stop_id, model_version, feed_id, model_eta_s,
                 schedule_eta_s, official_eta_s, official_received_at)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            ON CONFLICT DO NOTHING
            RETURNING model_eta_s
            """);
        AddKey(insert, prediction);
        insert.Parameters.Add(new NpgsqlParameter { Value = prediction.FeedId });
        insert.Parameters.Add(new NpgsqlParameter { Value = prediction.ModelEtaSeconds });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Double, Value = (object?)prediction.ScheduleEtaSeconds ?? DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Double, Value = (object?)prediction.OfficialEtaSeconds ?? DBNull.Value });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = (object?)prediction.OfficialReceivedAt ?? DBNull.Value });
        if (await insert.ExecuteScalarAsync(cancellationToken) is double eta)
        {
            return eta;
        }

        // A separate statement sees the committed winner even when the insert waited on a concurrent retry.
        await using var read = dataSource.CreateCommand(
            """
            SELECT model_eta_s FROM public.eta_predictions
            WHERE decision_at = $1 AND arrival_id = $2 AND stop_id = $3 AND model_version = $4
            """);
        AddKey(read, prediction);
        return (double)(await read.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("The recorded ETA disappeared before the retry was read."));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EtaQuality>> ReadQualityAsync(DateTimeOffset asOf, CancellationToken cancellationToken)
    {
        await using var query = dataSource.CreateCommand(
            """
            WITH matched AS (
                SELECT p.feed_id, p.model_version, p.arrival_id, p.model_eta_s, p.schedule_eta_s, p.official_eta_s,
                       extract(epoch FROM (arrival.at - p.decision_at))::float8 AS actual_s
                FROM public.eta_predictions p
                LEFT JOIN LATERAL (
                    SELECT e.at FROM public.stop_events e
                    WHERE e.id = p.arrival_id AND e.feed_id = p.feed_id AND e.stop_id = p.stop_id
                      AND e.kind = 'arrival' AND e.at > p.decision_at
                      AND e.at <= p.decision_at + interval '30 minutes'
                      AND e.at > $1 - interval '1 hour' AND e.at <= $1
                    ORDER BY e.at
                    LIMIT 1
                ) arrival ON true
                WHERE p.decision_at >= $1 - interval '1 hour' AND p.decision_at < $1
            )
            SELECT feed_id, model_version, count(*), count(actual_s), avg(abs(model_eta_s - actual_s)),
                   count(schedule_eta_s - actual_s),
                   avg(abs(model_eta_s - actual_s)) FILTER (WHERE schedule_eta_s IS NOT NULL),
                   avg(abs(schedule_eta_s - actual_s)),
                   count(official_eta_s - actual_s),
                   avg(abs(model_eta_s - actual_s)) FILTER (WHERE official_eta_s IS NOT NULL),
                   avg(abs(official_eta_s - actual_s)),
                   count(DISTINCT arrival_id) FILTER (WHERE schedule_eta_s IS NOT NULL AND actual_s IS NOT NULL)
            FROM matched
            GROUP BY feed_id, model_version
            ORDER BY feed_id, model_version
            """);
        query.Parameters.Add(new NpgsqlParameter { Value = asOf });
        var result = new List<EtaQuality>();
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(new EtaQuality(
                reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3), NullableDouble(reader, 4),
                new EtaErrorPair(reader.GetInt64(5), NullableDouble(reader, 6), NullableDouble(reader, 7)),
                new EtaErrorPair(reader.GetInt64(8), NullableDouble(reader, 9), NullableDouble(reader, 10)), reader.GetInt64(11)));
        }

        return result;
    }

    private static double? NullableDouble(NpgsqlDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetDouble(index);

    private static void AddKey(NpgsqlCommand command, EtaPredictionRecord prediction)
    {
        command.Parameters.Add(new NpgsqlParameter { Value = prediction.DecisionAt });
        command.Parameters.Add(new NpgsqlParameter { Value = prediction.ArrivalId });
        command.Parameters.Add(new NpgsqlParameter { Value = prediction.StopId });
        command.Parameters.Add(new NpgsqlParameter { Value = prediction.ModelVersion });
    }
}
