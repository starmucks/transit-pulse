using TransitPulse.Domain;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Worker.Kafka;

/// <summary>Holds the last accepted map update for each vehicle until Redis acknowledges the flush.</summary>
internal sealed class HotPositionBuffer(IVehicleGeoStore store)
{
    private readonly Dictionary<(string FeedId, string VehicleId), EnrichedPosition> _latest = new();

    /// <summary>Number of distinct map entries awaiting a write.</summary>
    public int Count => _latest.Count;

    /// <summary>Replaces the pending entry for the feed and vehicle.</summary>
    /// <param name="update">A point accepted by the hot thinner in increasing observation time.</param>
    public void Add(EnrichedPosition update)
    {
        var position = update.Position;
        _latest[(position.FeedId, position.VehicleId)] = update;
    }

    /// <summary>Clears the pending entries only after the write succeeds.</summary>
    /// <param name="stopping">Cancels the Redis write.</param>
    public async Task FlushAsync(CancellationToken stopping)
    {
        if (_latest.Count == 0)
        {
            return;
        }

        await store.UpsertManyAsync(_latest.Values.ToArray(), stopping);
        _latest.Clear();
    }
}
