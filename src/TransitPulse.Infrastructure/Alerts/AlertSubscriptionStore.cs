using Npgsql;
using NpgsqlTypes;

namespace TransitPulse.Infrastructure.Alerts;

/// <summary>CRUD for <c>public.alert_subscriptions</c> (stage 5.5).</summary>
public class AlertSubscriptionStore(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Inserts a subscription. A second call with the same natural key is a no-op and returns the existing id.
    /// </summary>
    public async Task<Guid> UpsertAsync(
        string chatId,
        string feedId,
        string routeId,
        string? stopId,
        IReadOnlyList<int> daysOfWeek,
        TimeOnly windowStartUtc,
        TimeOnly windowEndUtc,
        int delayThresholdSec,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chatId);
        ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
        ArgumentException.ThrowIfNullOrWhiteSpace(routeId);
        ArgumentNullException.ThrowIfNull(daysOfWeek);
        if (daysOfWeek.Count == 0)
        {
            throw new ArgumentException("At least one weekday is required.", nameof(daysOfWeek));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(delayThresholdSec);

        var id = Guid.CreateVersion7();
        var days = daysOfWeek.Distinct().OrderBy(d => d).ToArray();
        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO public.alert_subscriptions (
                id, chat_id, feed_id, route_id, stop_id, days_of_week,
                window_start_utc, window_end_utc, delay_threshold_sec)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            ON CONFLICT ON CONSTRAINT alert_subscriptions_natural_key
                DO UPDATE SET created_at = public.alert_subscriptions.created_at
            RETURNING id
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = chatId });
        command.Parameters.Add(new NpgsqlParameter { Value = feedId });
        command.Parameters.Add(new NpgsqlParameter { Value = routeId });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)stopId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { Value = days });
        command.Parameters.Add(new NpgsqlParameter { Value = windowStartUtc.ToTimeSpan(), NpgsqlDbType = NpgsqlDbType.Time });
        command.Parameters.Add(new NpgsqlParameter { Value = windowEndUtc.ToTimeSpan(), NpgsqlDbType = NpgsqlDbType.Time });
        command.Parameters.Add(new NpgsqlParameter { Value = delayThresholdSec });

        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is Guid existing ? existing : id;
    }

    /// <summary>Lists every subscription for one feed (fan-out).</summary>
    public async Task<IReadOnlyList<AlertSubscriptionRecord>> ListByFeedAsync(
        string feedId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(feedId);
        await using var command = dataSource.CreateCommand(
            """
            SELECT id, chat_id, feed_id, route_id, stop_id, days_of_week,
                   window_start_utc, window_end_utc, delay_threshold_sec, created_at
            FROM public.alert_subscriptions
            WHERE feed_id = $1
            ORDER BY created_at, id
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = feedId });
        return await ReadAllAsync(command, cancellationToken);
    }

    /// <summary>Lists subscriptions for one chat (bot <c>/list</c>).</summary>
    public async Task<IReadOnlyList<AlertSubscriptionRecord>> ListByChatAsync(
        string chatId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chatId);
        await using var command = dataSource.CreateCommand(
            """
            SELECT id, chat_id, feed_id, route_id, stop_id, days_of_week,
                   window_start_utc, window_end_utc, delay_threshold_sec, created_at
            FROM public.alert_subscriptions
            WHERE chat_id = $1
            ORDER BY created_at, id
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = chatId });
        return await ReadAllAsync(command, cancellationToken);
    }

    /// <summary>Deletes one subscription owned by <paramref name="chatId"/>. Returns whether a row was removed.</summary>
    public async Task<bool> DeleteAsync(Guid id, string chatId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(chatId);
        await using var command = dataSource.CreateCommand(
            """
            DELETE FROM public.alert_subscriptions
            WHERE id = $1 AND chat_id = $2
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = chatId });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static async Task<IReadOnlyList<AlertSubscriptionRecord>> ReadAllAsync(
        NpgsqlCommand command,
        CancellationToken cancellationToken)
    {
        var rows = new List<AlertSubscriptionRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var days = (int[])reader.GetValue(5);
            rows.Add(new AlertSubscriptionRecord(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                days,
                TimeOnly.FromTimeSpan(reader.GetFieldValue<TimeSpan>(6)),
                TimeOnly.FromTimeSpan(reader.GetFieldValue<TimeSpan>(7)),
                reader.GetInt32(8),
                reader.GetFieldValue<DateTimeOffset>(9)));
        }

        return rows;
    }
}
