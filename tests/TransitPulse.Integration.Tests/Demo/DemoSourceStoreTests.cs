using StackExchange.Redis;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Demo;
using TransitPulse.Infrastructure.Redis;
using TransitPulse.Integration.Tests.Redis;

namespace TransitPulse.Integration.Tests.Demo;

public sealed class DemoSourceStoreTests(RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ConnectionMultiplexer? _connection;

    public async ValueTask InitializeAsync() =>
        _connection = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);

    public ValueTask DisposeAsync()
    {
        _connection?.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Request_sets_desired_status_and_bumps_epoch()
    {
        var connection = _connection!;
        var store = new DemoSourceStore(connection);
        var db = connection.GetDatabase();
        await db.KeyDeleteAsync(DemoSourceProtocol.DesiredKey);
        await db.KeyDeleteAsync(DemoSourceProtocol.StatusKey);
        await db.KeyDeleteAsync(DemoSourceProtocol.EpochKey);

        await store.RequestAsync(DemoSourceProtocol.Replay, Ct);

        Assert.Equal(DemoSourceProtocol.Replay, (string)(await db.StringGetAsync(DemoSourceProtocol.DesiredKey))!);
        Assert.Equal(DemoSourceProtocol.Switching, (string)(await db.StringGetAsync(DemoSourceProtocol.StatusKey))!);
        Assert.Equal(1, (long)await db.StringGetAsync(DemoSourceProtocol.EpochKey));
    }

    [Fact]
    public async Task ClearHotMap_removes_geo_and_vehicle_hashes()
    {
        var connection = _connection!;
        var store = new DemoSourceStore(connection);
        var db = connection.GetDatabase();
        var geo = VehicleGeoStore.GeoKey("hsl");
        var vehicle = VehicleGeoStore.AttributeKey("hsl", "bus-1");
        await db.GeoAddAsync(geo, 24.9, 60.1, "bus-1");
        await db.HashSetAsync(vehicle, [new HashEntry("route_id", "1")]);

        await store.ClearHotMapAsync(Ct);

        Assert.False(await db.KeyExistsAsync(geo));
        Assert.False(await db.KeyExistsAsync(vehicle));
    }
}
