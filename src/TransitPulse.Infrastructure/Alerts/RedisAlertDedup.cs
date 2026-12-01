using StackExchange.Redis;

namespace TransitPulse.Infrastructure.Alerts;

/// <summary>
/// Cross-process outbound alert dedup via Redis <c>SET key token NX</c>. The value is an ownership token so only the
/// claimant may release or extend the key (C4 under concurrent Workers).
/// </summary>
public sealed class RedisAlertDedup
{
    private static readonly LuaScript _releaseIfOwner = LuaScript.Prepare(
        """
        if redis.call('GET', @key) == @token then
          return redis.call('DEL', @key)
        end
        return 0
        """);

    private static readonly LuaScript _extendIfOwner = LuaScript.Prepare(
        """
        if redis.call('GET', @key) == @token then
          return redis.call('PEXPIRE', @key, @ttlMs)
        end
        return 0
        """);

    private readonly IDatabase _database;
    private readonly TimeSpan _processingLease;

    /// <summary>Creates a dedup store over a Redis connection.</summary>
    /// <param name="connection">Shared multiplexer from Aspire or tests.</param>
    /// <param name="processingLease">Short TTL while a send is in flight; must be positive.</param>
    public RedisAlertDedup(IConnectionMultiplexer connection, TimeSpan processingLease)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (processingLease <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(processingLease), processingLease, "Must be positive.");
        }

        _database = connection.GetDatabase();
        _processingLease = processingLease;
    }

    /// <summary>Redis key for one outbound alert identity.</summary>
    public static string Key(string dedupKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dedupKey);
        return $"transitpulse:alert:{dedupKey}";
    }

    /// <summary>
    /// Tries to claim <paramref name="dedupKey"/> for sending. Returns an ownership token when this caller won
    /// SET NX; otherwise <see langword="null"/>.
    /// </summary>
    public async Task<string?> TryClaimAsync(string dedupKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var token = Guid.CreateVersion7().ToString("N");
        var won = await _database.StringSetAsync(
            Key(dedupKey),
            token,
            _processingLease,
            When.NotExists);
        return won ? token : null;
    }

    /// <summary>
    /// Extends the claim to the long dedup window after a successful send. No-op when the token does not own the key.
    /// </summary>
    public async Task ExtendAsync(
        string dedupKey,
        string token,
        TimeSpan dedupTtl,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (dedupTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(dedupTtl), dedupTtl, "Must be positive.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        await _database.ScriptEvaluateAsync(
            _extendIfOwner,
            new { key = (RedisKey)Key(dedupKey), token = (RedisValue)token, ttlMs = (long)dedupTtl.TotalMilliseconds });
    }

    /// <summary>
    /// Releases a claim after a failed send so backoff retry can reclaim. Deletes only when <paramref name="token"/>
    /// still owns the key.
    /// </summary>
    public async Task ReleaseAsync(string dedupKey, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        await _database.ScriptEvaluateAsync(
            _releaseIfOwner,
            new { key = (RedisKey)Key(dedupKey), token = (RedisValue)token });
    }
}
