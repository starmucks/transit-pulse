using StackExchange.Redis;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Integration.Tests.Redis;

public sealed class VehicleViewportReaderTests(RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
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
    public async Task List_returns_vehicles_inside_the_box_and_skips_expired_hashes()
    {
        const string feed = "hsl-box";
        var writer = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        await writer.UpsertManyAsync(
            [
                Enriched(feed, "inside", 24.94, 60.17, "1009", at),
                Enriched(feed, "outside", 25.5, 60.5, "1009", at),
            ],
            Ct);

        // GEO member without a hash must be ignored.
        await _connection!.GetDatabase().GeoAddAsync(VehicleGeoStore.GeoKey(feed), 24.95, 60.18, "ghost");

        var reader = new VehicleViewportReader(_connection);
        var box = new GeoBoundingBox(24.9, 60.15, 25.0, 60.2);

        var vehicles = await reader.ListInBoxAsync(feed, box, routeId: null, limit: 50, Ct);

        Assert.Equal(["inside"], vehicles.Select(v => v.VehicleId));
        Assert.Equal("1009", vehicles[0].RouteId);
        Assert.NotNull(vehicles[0].RedisWrittenAt);
        Assert.Null(vehicles[0].NextStopId);
    }

    [Fact]
    public async Task List_returns_the_next_stop_from_the_attribute_hash()
    {
        const string feed = "hsl-next-stop";
        var writer = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        await writer.UpsertManyAsync(
            [
                new EnrichedPosition(
                    new VehiclePosition(feed, "tram", "1009_trip", "1009", 60.17, 24.94, null, 90f, null, null, at),
                    new ScheduledProgress(
                        "1009_trip",
                        "1009",
                        0,
                        DateOnly.FromDateTime(at.UtcDateTime),
                        0,
                        new EnrichedStop("1020453", 4, 43200, 43200)),
                    30),
            ],
            Ct);

        var reader = new VehicleViewportReader(_connection!);
        var vehicles = await reader.ListInBoxAsync(feed, new GeoBoundingBox(24.9, 60.15, 25.0, 60.2), null, 50, Ct);

        Assert.Equal("1020453", Assert.Single(vehicles).NextStopId);
    }

    [Fact]
    public async Task Find_returns_one_live_vehicle_and_skips_an_expired_hash()
    {
        const string feed = "hsl-find";
        var writer = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        await writer.UpsertManyAsync([Enriched(feed, "40/466", 24.94, 60.17, "1009", at)], Ct);
        await _connection!.GetDatabase().GeoAddAsync(VehicleGeoStore.GeoKey(feed), 24.95, 60.18, "ghost");

        var reader = new VehicleViewportReader(_connection);
        var found = await reader.FindAsync(feed, "40/466", Ct);
        var missing = await reader.FindAsync(feed, "ghost", Ct);

        Assert.NotNull(found);
        Assert.Equal("40/466", found.VehicleId);
        Assert.Equal(24.94, found.Lon, 5);
        Assert.Equal(60.17, found.Lat, 5);
        Assert.Null(missing);
    }

    [Fact]
    public async Task Rectangular_viewports_use_longitude_for_width_and_latitude_for_height()
    {
        const string feed = "hsl-rectangle";
        var writer = new VehicleGeoStore(_connection!);
        var at = DateTimeOffset.UtcNow;
        await writer.UpsertManyAsync(
            [
                Enriched(feed, "west", 24.91, 60.17, "1009", at),
                Enriched(feed, "east", 24.99, 60.17, "1009", at),
                Enriched(feed, "north", 24.95, 60.19, "1009", at),
                Enriched(feed, "south", 24.95, 60.15, "1009", at),
            ],
            Ct);

        var reader = new VehicleViewportReader(_connection!);
        var wide = new GeoBoundingBox(24.90, 60.16, 25.00, 60.18);
        var tall = new GeoBoundingBox(24.93, 60.14, 24.97, 60.20);
        var horizontal = await reader.ListInBoxAsync(feed, wide, null, 50, Ct);
        var vertical = await reader.ListInBoxAsync(feed, tall, null, 50, Ct);

        Assert.Equal(["east", "west"], horizontal.Select(v => v.VehicleId).Order(StringComparer.Ordinal));
        Assert.Equal(["north", "south"], vertical.Select(v => v.VehicleId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task List_filters_by_route_id()
    {
        const string feed = "hsl-route";
        var writer = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        await writer.UpsertManyAsync(
            [
                Enriched(feed, "tram", 24.94, 60.17, "1009", at),
                Enriched(feed, "bus", 24.945, 60.175, "2015", at),
            ],
            Ct);

        var reader = new VehicleViewportReader(_connection!);
        var box = new GeoBoundingBox(24.9, 60.15, 25.0, 60.2);

        var vehicles = await reader.ListInBoxAsync(feed, box, routeId: "1009", limit: 50, Ct);

        Assert.Equal(["tram"], vehicles.Select(v => v.VehicleId));
    }

    [Fact]
    public async Task List_is_not_starved_by_nearer_geo_members_without_hashes()
    {
        // GEOSEARCH COUNT used to equal `limit`, so stale members nearest the centre hid live vehicles.
        const string feed = "hsl-stale-starvation";
        var writer = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        await writer.UpsertManyAsync(
            [Enriched(feed, "live-edge", 24.99, 60.17, "1009", at)],
            Ct);

        var db = _connection!.GetDatabase();
        var geoKey = VehicleGeoStore.GeoKey(feed);
        for (var i = 0; i < 8; i++)
        {
            await db.GeoAddAsync(geoKey, 24.940 + i * 0.0001, 60.170, $"ghost-{i}");
        }

        var reader = new VehicleViewportReader(_connection);
        var box = new GeoBoundingBox(24.9, 60.15, 25.0, 60.2);
        var vehicles = await reader.ListInBoxAsync(feed, box, routeId: null, limit: 5, Ct);

        Assert.Equal(["live-edge"], vehicles.Select(v => v.VehicleId));
    }

    [Fact]
    public async Task List_by_route_is_not_starved_by_nearer_vehicles_on_other_routes()
    {
        // GEOSEARCH returns by distance from the box centre. A low pre-filter COUNT would
        // keep only the nearby buses and drop the farther tram before route matching.
        const string feed = "hsl-route-starvation";
        var writer = new VehicleGeoStore(_connection!, TimeSpan.FromSeconds(120));
        var at = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        var others = Enumerable.Range(0, 8)
            .Select(i => Enriched(feed, $"bus-{i}", 24.940 + i * 0.0001, 60.170, "2015", at))
            .Append(Enriched(feed, "tram", 24.96, 60.17, "1009", at))
            .ToArray();
        await writer.UpsertManyAsync(others, Ct);

        var reader = new VehicleViewportReader(_connection!);
        var box = new GeoBoundingBox(24.9, 60.15, 25.0, 60.2);

        var vehicles = await reader.ListInBoxAsync(feed, box, routeId: "1009", limit: 5, Ct);

        Assert.Equal(["tram"], vehicles.Select(v => v.VehicleId));
    }

    private static EnrichedPosition Enriched(
        string feedId, string vehicleId, double lon, double lat, string routeId, DateTimeOffset at) =>
        new(
            new VehiclePosition(feedId, vehicleId, $"{routeId}_trip", routeId, lat, lon, null, 90f, null, null, at),
            new ScheduledProgress($"{routeId}_trip", routeId, 0, DateOnly.FromDateTime(at.UtcDateTime), 0, null),
            30);
}
