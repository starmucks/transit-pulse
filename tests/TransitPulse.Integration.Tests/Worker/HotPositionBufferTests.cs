using TransitPulse.Domain;
using TransitPulse.Infrastructure.Redis;
using TransitPulse.Worker.Kafka;

namespace TransitPulse.Integration.Tests.Worker;

public sealed class HotPositionBufferTests
{
    [Fact]
    public async Task Retry_preserves_the_last_update_per_feed_and_vehicle_until_success()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new RecordingStore();
        var buffer = new HotPositionBuffer(store);
        var first = Point("hsl", "1", 1);
        var otherFeed = Point("mbta", "1", 2);
        var otherVehicle = Point("hsl", "2", 3);
        var latest = Point("hsl", "1", 4);
        buffer.Add(first);
        buffer.Add(otherFeed);
        buffer.Add(otherVehicle);
        buffer.Add(latest);

        await Assert.ThrowsAsync<TimeoutException>(() => buffer.FlushAsync(ct));
        Assert.Equal(3, buffer.Count);
        await buffer.FlushAsync(ct);
        Assert.Equal(0, buffer.Count);
        await buffer.FlushAsync(ct);

        Assert.Equal(2, store.Writes.Count);
        Assert.All(store.Writes, batch =>
        {
            Assert.Equal(3, batch.Count);
            Assert.Contains(latest, batch);
            Assert.Contains(otherFeed, batch);
            Assert.Contains(otherVehicle, batch);
        });

        buffer.Add(Point("hsl", "1", 5));
        await buffer.FlushAsync(ct);
        Assert.Equal(Point("hsl", "1", 5), Assert.Single(store.Writes[2]));
    }

    private static EnrichedPosition Point(string feed, string vehicle, int seconds) =>
        new(new VehiclePosition(feed, vehicle, "trip", "route", 60.17, 24.94, 8f, 180f, 0, null,
            DateTimeOffset.UnixEpoch.AddSeconds(seconds)), null, seconds);

    private sealed class RecordingStore : IVehicleGeoStore
    {
        public List<IReadOnlyList<EnrichedPosition>> Writes { get; } = [];

        public Task UpsertManyAsync(IReadOnlyList<EnrichedPosition> positions, CancellationToken cancellationToken)
        {
            Writes.Add(positions);
            return Writes.Count == 1 ? Task.FromException(new TimeoutException()) : Task.CompletedTask;
        }
    }
}
