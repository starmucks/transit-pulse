using Npgsql;
using TransitPulse.Domain;

namespace TransitPulse.Infrastructure.Alerts;

/// <summary>
/// Durable outbound alert intents. Enqueue is idempotent on <c>dedup_key</c>; the Worker dispatcher claims rows with
/// <c>FOR UPDATE SKIP LOCKED</c>, sends through <see cref="IMessengerChannel"/>, and records terminal status.
/// </summary>
public class AlertOutboxStore(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Inserts a pending alert. A second call with the same <paramref name="dedupKey"/> is a no-op (C4: redelivery
    /// must not create a second notification intent).
    /// </summary>
    /// <returns><see langword="true"/> when a new row was inserted; <see langword="false"/> when the key already existed.</returns>
    public async Task<bool> EnqueueAsync(
        string dedupKey,
        string recipient,
        string body,
        DateTimeOffset nextAttemptAt,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dedupKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        ArgumentNullException.ThrowIfNull(body);

        await using var command = dataSource.CreateCommand(
            """
            INSERT INTO public.alert_outbox (id, dedup_key, recipient, body, status, next_attempt_at)
            VALUES ($1, $2, $3, $4, 'pending', $5)
            ON CONFLICT (dedup_key) DO NOTHING
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = Guid.CreateVersion7() });
        command.Parameters.Add(new NpgsqlParameter { Value = dedupKey });
        command.Parameters.Add(new NpgsqlParameter { Value = recipient });
        command.Parameters.Add(new NpgsqlParameter { Value = body });
        command.Parameters.Add(new NpgsqlParameter { Value = nextAttemptAt });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>
    /// Atomically claims due rows (<c>pending</c> whose time has come, or <c>sending</c> whose lease expired) into
    /// <c>sending</c> with a fresh lease. Uses <c>FOR UPDATE SKIP LOCKED</c> so two Workers cannot claim the same row.
    /// </summary>
    public async Task<IReadOnlyList<AlertOutboxRecord>> ClaimDueAsync(
        int limit,
        DateTimeOffset now,
        TimeSpan lease,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        if (lease <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lease), lease, "Must be positive.");
        }

        var leaseUntil = now + lease;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            WITH due AS (
                SELECT id
                FROM public.alert_outbox
                WHERE (status = 'pending' AND next_attempt_at <= $1)
                   OR (status = 'sending' AND (lease_until IS NULL OR lease_until < $1))
                ORDER BY next_attempt_at, created_at
                LIMIT $2
                FOR UPDATE SKIP LOCKED
            )
            UPDATE public.alert_outbox AS o
            SET status = 'sending',
                lease_until = $3,
                last_error = NULL
            FROM due
            WHERE o.id = due.id
            RETURNING o.id, o.dedup_key, o.recipient, o.body, o.attempt_count
            """,
            connection,
            transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = now });
        command.Parameters.Add(new NpgsqlParameter { Value = limit });
        command.Parameters.Add(new NpgsqlParameter { Value = leaseUntil });

        var rows = new List<AlertOutboxRecord>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(new AlertOutboxRecord(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetInt32(4)));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return rows;
    }

    /// <summary>Marks a <c>sending</c> row as successfully delivered. No-op if another worker already finalized it.</summary>
    public virtual async Task<bool> MarkSentAsync(Guid id, DateTimeOffset sentAt, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'sent', sent_at = $2, lease_until = NULL, last_error = NULL
            WHERE id = $1 AND status = 'sending'
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = sentAt });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>
    /// Marks a <c>sending</c> row as suppressed because Redis already recorded a completed send.
    /// </summary>
    public virtual async Task<bool> MarkSuppressedAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'suppressed', lease_until = NULL, last_error = 'redis dedup key already done'
            WHERE id = $1 AND status = 'sending'
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>
    /// Returns a <c>sending</c> row to <c>pending</c> without bumping <c>attempt_count</c> (another Worker still holds
    /// an in-flight Redis claim).
    /// </summary>
    public virtual async Task<bool> MarkRequeueAsync(
        Guid id,
        DateTimeOffset nextAttemptAt,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'pending',
                next_attempt_at = $2,
                lease_until = NULL,
                last_error = 'redis claim held in-flight by another worker'
            WHERE id = $1 AND status = 'sending'
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = nextAttemptAt });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>Records a failed attempt and returns the row to <c>pending</c> with backoff.</summary>
    public virtual async Task<bool> MarkRetryAsync(
        Guid id,
        int attemptCount,
        DateTimeOffset nextAttemptAt,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attemptCount, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

        await using var command = dataSource.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'pending',
                attempt_count = $2,
                next_attempt_at = $3,
                lease_until = NULL,
                last_error = $4
            WHERE id = $1 AND status = 'sending'
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = attemptCount });
        command.Parameters.Add(new NpgsqlParameter { Value = nextAttemptAt });
        command.Parameters.Add(new NpgsqlParameter { Value = Truncate(errorMessage, 500) });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    /// <summary>Marks a <c>sending</c> row as permanently failed after the retry budget is exhausted.</summary>
    public virtual async Task<bool> MarkFailedAsync(Guid id, string errorMessage, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorMessage);

        await using var command = dataSource.CreateCommand(
            """
            UPDATE public.alert_outbox
            SET status = 'failed', lease_until = NULL, last_error = $2
            WHERE id = $1 AND status = 'sending'
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = Truncate(errorMessage, 500) });
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
