using Microsoft.Extensions.Options;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Alerts;

namespace TransitPulse.Worker.Alerts;

/// <summary>
/// Claims due outbox rows, wins Redis SET NX with an ownership token, sends through <see cref="IMessengerChannel"/>,
/// and records sent / suppressed / retry.
/// </summary>
internal sealed class AlertDispatcher(
    AlertOutboxStore store,
    RedisAlertDedup dedup,
    IMessengerChannel channel,
    IOptions<AlertDispatchOptions> options,
    TimeProvider timeProvider)
{
    private readonly AlertDispatchOptions _options = options.Value;

    /// <summary>Processes one batch of due outbox rows.</summary>
    /// <returns>How many rows were claimed this tick.</returns>
    public async Task<int> DispatchDueAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var due = await store.ClaimDueAsync(_options.BatchSize, now, _options.ProcessingLease, cancellationToken);
        foreach (var row in due)
        {
            await DispatchOneAsync(row, now, cancellationToken);
        }

        return due.Count;
    }

    private async Task DispatchOneAsync(AlertOutboxRecord row, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var token = await dedup.TryClaimAsync(row.DedupKey, cancellationToken);
        if (token is null)
        {
            await HandleClaimMissAsync(row, now, cancellationToken);
            return;
        }

        try
        {
            await channel.SendAsync(
                new MessengerMessage(row.Recipient, row.Body, row.DedupKey),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Leave Redis inflight lease and Postgres sending row; a later tick reclaims after lease_until.
            throw;
        }
        catch (Exception ex)
        {
            await dedup.ReleaseAsync(row.DedupKey, token, cancellationToken);
            await ScheduleSendRetryAsync(row, now, ex.Message, cancellationToken);
            return;
        }

        // Send succeeded: never Release and never retry the messenger — only finalize Redis + outbox.
        await FinalizeAfterSendAsync(row, token, cancellationToken);
    }

    private async Task HandleClaimMissAsync(
        AlertOutboxRecord row,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var state = await dedup.InspectAsync(row.DedupKey, cancellationToken);
        switch (state)
        {
            case AlertDedupKeyState.Done:
                await store.MarkSuppressedAsync(row.Id, cancellationToken);
                return;
            case AlertDedupKeyState.InFlight:
                // Another Worker is still sending; retry soon without burning attempt budget.
                await store.MarkRequeueAsync(row.Id, now + TimeSpan.FromSeconds(5), cancellationToken);
                return;
            default:
                // Key vanished between SET NX miss and GET — requeue without incrementing attempts.
                await store.MarkRequeueAsync(row.Id, now, cancellationToken);
                return;
        }
    }

    private async Task FinalizeAfterSendAsync(
        AlertOutboxRecord row,
        string token,
        CancellationToken cancellationToken)
    {
        try
        {
            // Must establish the done barrier even when ownership was lost (MarkDone → 0); never Release after send.
            await dedup.EnsureDoneAfterSendAsync(row.DedupKey, token, cancellationToken);
        }
        catch
        {
            // Ignore Redis errors after a successful send; MarkSent below still closes the outbox row.
        }

        try
        {
            await store.MarkSentAsync(row.Id, timeProvider.GetUtcNow(), cancellationToken);
        }
        catch
        {
            // Row may stay sending until lease reclaim; Redis done/inflight prevents a second messenger send.
        }
    }

    private async Task ScheduleSendRetryAsync(
        AlertOutboxRecord row,
        DateTimeOffset now,
        string error,
        CancellationToken cancellationToken)
    {
        var attempts = row.AttemptCount + 1;
        if (attempts >= _options.MaxAttempts)
        {
            await store.MarkFailedAsync(row.Id, error, cancellationToken);
            return;
        }

        await store.MarkRetryAsync(row.Id, attempts, now + NextDelay(attempts), error, cancellationToken);
    }

    /// <summary>Exponential backoff: base * 2^(attempt-1), capped at <see cref="AlertDispatchOptions.RetryMaxDelay"/>.</summary>
    internal TimeSpan NextDelay(int attemptCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attemptCount, 1);
        var factor = Math.Pow(2, attemptCount - 1);
        var millis = _options.RetryBaseDelay.TotalMilliseconds * factor;
        var capped = Math.Min(millis, _options.RetryMaxDelay.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(capped);
    }
}
