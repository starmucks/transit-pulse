using StackExchange.Redis;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Infrastructure.Demo;

/// <summary>Reads and writes the demo Live↔Replay desired mode and clears the hot map layer.</summary>
public sealed class DemoSourceStore(IConnectionMultiplexer connection)
{
    private readonly IDatabase _database = connection.GetDatabase();

    /// <summary>Current desired mode (<see cref="DemoSourceProtocol.Live"/> or <see cref="DemoSourceProtocol.Replay"/>), or null when unset.</summary>
    public async Task<string?> GetDesiredAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _database.StringGetAsync(DemoSourceProtocol.DesiredKey);
        return value.HasValue ? value.ToString() : null;
    }

    /// <summary>Status reported by the Ingestor, or null when unset.</summary>
    public async Task<string?> GetStatusAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _database.StringGetAsync(DemoSourceProtocol.StatusKey);
        return value.HasValue ? value.ToString() : null;
    }

    /// <summary>
    /// Sets the desired mode and marks status as switching so the UI can disable the control until the Ingestor
    /// reports the new mode.
    /// </summary>
    public async Task RequestAsync(string mode, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mode);
        if (mode is not (DemoSourceProtocol.Live or DemoSourceProtocol.Replay))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Use 'live' or 'replay'.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        await _database.StringSetAsync(DemoSourceProtocol.StatusKey, DemoSourceProtocol.Switching);
        await _database.StringSetAsync(DemoSourceProtocol.DesiredKey, mode);
        // Epoch changes even when mode is unchanged (replay again after replay-complete).
        await _database.StringIncrementAsync(DemoSourceProtocol.EpochKey);
    }

    /// <summary>Deletes GEO keys and vehicle attribute hashes for the known map feeds so the previous mode does not linger.</summary>
    public async Task ClearHotMapAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var endpoints = connection.GetEndPoints();
        if (endpoints.Length == 0)
        {
            return;
        }

        // Demo/Aspire use a single Redis node; SCAN per server covers every vehicle hash without KEYS.
        var server = connection.GetServer(endpoints[0]);
        var pending = new List<Task>();
        foreach (var feedId in DemoSourceProtocol.MapFeedIds)
        {
            pending.Add(_database.KeyDeleteAsync(VehicleGeoStore.GeoKey(feedId)));
            await foreach (var key in server.KeysAsync(pattern: $"transitpulse:vehicle:{feedId}:*"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                pending.Add(_database.KeyDeleteAsync(key));
                if (pending.Count >= 256)
                {
                    await Task.WhenAll(pending);
                    pending.Clear();
                }
            }
        }

        if (pending.Count > 0)
        {
            await Task.WhenAll(pending);
        }
    }
}
