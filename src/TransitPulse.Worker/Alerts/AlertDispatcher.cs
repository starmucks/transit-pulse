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
            await store.MarkSuppressedAsync(row.Id, cancellationToken);
            return;
        }

        try
        {
            await channel.SendAsync(
                new MessengerMessage(row.Recipient, row.Body, row.DedupKey),
                cancellationToken);
            await dedup.ExtendAsync(row.DedupKey, token, _options.DedupTtl, cancellationToken);
            await store.MarkSentAsync(row.Id, timeProvider.GetUtcNow(), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Leave Redis lease and Postgres sending row; a later tick reclaims after lease_until.
            throw;
        }
        catch (Exception ex)
        {
            await dedup.ReleaseAsync(row.DedupKey, token, cancellationToken);
            var attempts = row.AttemptCount + 1;
            if (attempts >= _options.MaxAttempts)
            {
                await store.MarkFailedAsync(row.Id, ex.Message, cancellationToken);
                return;
            }

            var delay = NextDelay(attempts);
            await store.MarkRetryAsync(row.Id, attempts, now + delay, ex.Message, cancellationToken);
        }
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
