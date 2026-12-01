using StackExchange.Redis;

namespace TransitPulse.Infrastructure.Alerts;

/// <summary>Observed state of a Redis dedup key.</summary>
public enum AlertDedupKeyState
{
    /// <summary>Key is absent.</summary>
    Missing,

    /// <summary>Send is in flight (<c>inflight:</c> value, short TTL).</summary>
    InFlight,

    /// <summary>Send already completed (<c>done:</c> value, long dedup TTL).</summary>
    Done,
}

/// <summary>
/// Cross-process outbound alert dedup via Redis. Values are <c>inflight:{token}</c> while sending and
/// <c>done:{token}</c> after a successful hand-off so reclaim can tell “still working” from “already notified” (C4).
/// </summary>
public class RedisAlertDedup
{
    private const string InFlightPrefix = "inflight:";
    private const string DonePrefix = "done:";

    private static readonly LuaScript _releaseIfOwner = LuaScript.Prepare(
        """
        local v = redis.call('GET', @key)
        if v == @inflight then
          return redis.call('DEL', @key)
        end
        return 0
        """);

    private static readonly LuaScript _markDoneIfOwner = LuaScript.Prepare(
        """
        local v = redis.call('GET', @key)
        if v == @inflight then
          redis.call('SET', @key, @done, 'PX', @ttlMs)
          return 1
        end
        return 0
        """);

    private readonly IDatabase _database;
    private readonly TimeSpan _processingLease;
    private readonly TimeSpan _dedupTtl;

    /// <summary>Creates a dedup store over a Redis connection.</summary>
    /// <param name="connection">Shared multiplexer from Aspire or tests.</param>
    /// <param name="processingLease">TTL while a send is in flight; must be positive and less than <paramref name="dedupTtl"/>.</param>
    /// <param name="dedupTtl">TTL after a successful send; must be positive.</param>
    public RedisAlertDedup(IConnectionMultiplexer connection, TimeSpan processingLease, TimeSpan dedupTtl)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (processingLease <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(processingLease), processingLease, "Must be positive.");
        }

        if (dedupTtl <= processingLease)
        {
            throw new ArgumentOutOfRangeException(nameof(dedupTtl), dedupTtl, "Must be greater than processingLease.");
        }

        _database = connection.GetDatabase();
        _processingLease = processingLease;
        _dedupTtl = dedupTtl;
    }

    /// <summary>Redis key for one outbound alert identity.</summary>
    public static string Key(string dedupKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dedupKey);
        return $"transitpulse:alert:{dedupKey}";
    }

    /// <summary>
    /// Tries to claim <paramref name="dedupKey"/> for sending. Returns an ownership token when this caller won
    /// SET NX with an <c>inflight:</c> value; otherwise <see langword="null"/>.
    /// </summary>
    public virtual async Task<string?> TryClaimAsync(string dedupKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var token = Guid.CreateVersion7().ToString("N");
        var won = await _database.StringSetAsync(
            Key(dedupKey),
            InFlightPrefix + token,
            _processingLease,
            When.NotExists);
        return won ? token : null;
    }

    /// <summary>Classifies the current Redis key so reclaim can suppress vs requeue.</summary>
    public virtual async Task<AlertDedupKeyState> InspectAsync(string dedupKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _database.StringGetAsync(Key(dedupKey));
        if (value.IsNullOrEmpty)
        {
            return AlertDedupKeyState.Missing;
        }

        var text = value.ToString();
        if (text.StartsWith(DonePrefix, StringComparison.Ordinal))
        {
            return AlertDedupKeyState.Done;
        }

        if (text.StartsWith(InFlightPrefix, StringComparison.Ordinal))
        {
            return AlertDedupKeyState.InFlight;
        }

        // Legacy "1" / unknown → treat as done so we never double-send.
        return AlertDedupKeyState.Done;
    }

    /// <summary>
    /// Promotes an in-flight claim to <c>done:</c> with the long dedup TTL after a successful send.
    /// Returns <see langword="true"/> when this token still owned the key.
    /// </summary>
    public virtual async Task<bool> MarkDoneAsync(string dedupKey, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        var result = await _database.ScriptEvaluateAsync(
            _markDoneIfOwner,
            new
            {
                key = (RedisKey)Key(dedupKey),
                inflight = (RedisValue)(InFlightPrefix + token),
                done = (RedisValue)(DonePrefix + token),
                ttlMs = (long)_dedupTtl.TotalMilliseconds,
            });
        return (int)result == 1;
    }

    /// <summary>
    /// After a successful messenger send, ensures the Redis key is <c>done:</c> with the long dedup TTL.
    /// If ownership was lost (<see cref="MarkDoneAsync"/> returned false / key expired), forces the barrier so a
    /// reclaim cannot win SET NX and double-notify (C4).
    /// </summary>
    public virtual async Task EnsureDoneAfterSendAsync(
        string dedupKey,
        string token,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        if (await MarkDoneAsync(dedupKey, token, cancellationToken))
        {
            return;
        }

        // Ownership lost or key gone: still close the C4 barrier unconditionally.
        await _database.StringSetAsync(Key(dedupKey), DonePrefix + token, _dedupTtl);
    }

    /// <summary>
    /// Releases an in-flight claim after a failed send. Deletes only when <paramref name="token"/> still owns an
    /// <c>inflight:</c> value (never deletes a <c>done:</c> key).
    /// </summary>
    public virtual async Task ReleaseAsync(string dedupKey, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        await _database.ScriptEvaluateAsync(
            _releaseIfOwner,
            new
            {
                key = (RedisKey)Key(dedupKey),
                inflight = (RedisValue)(InFlightPrefix + token),
            });
    }
}
