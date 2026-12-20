using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using TransitPulse.Api;
using TransitPulse.Infrastructure.Gtfs;

namespace TransitPulse.Integration.Tests.Redis;

public sealed class StopCatalogueCacheTests(RedisFixture redis) : IClassFixture<RedisFixture>
{
    [Fact]
    public async Task Restart_reads_the_immutable_catalogue_from_redis_until_the_snapshot_changes()
    {
        var ct = TestContext.Current.CancellationToken;
        var reader = new StopReader();
        var original = new GtfsStop("1020453", "Central", 60.17, 24.94, 0, null);

        await using (var first = CreateServices())
        {
            var cache = first.GetRequiredService<HybridCache>();
            await cache.SetAsync("gtfs:hsl:7:stops", new[] { original with { Name = "Legacy" } }, cancellationToken: ct);
            var catalogue = new GtfsCatalogueCache(reader, cache);
            Assert.Equal(original, Assert.Single((await catalogue.GetStopsAsync("hsl", ct))!));
        }

        await using var second = CreateServices();
        var shared = second.GetRequiredService<HybridCache>();
        var legacy = await shared.GetOrCreateAsync<GtfsStop[]>(
            "gtfs:hsl:7:stops", _ => ValueTask.FromResult(Array.Empty<GtfsStop>()), cancellationToken: ct);
        Assert.Equal("Legacy", Assert.Single(legacy).Name);

        var restarted = new GtfsCatalogueCache(reader, shared);
        Assert.Equal(original, Assert.Single((await restarted.GetStopsAsync("hsl", ct))!));
        Assert.Equal([7], reader.Loads);

        reader.Snapshot = 8;
        var updated = Assert.Single((await restarted.GetStopsAsync("hsl", ct))!);
        Assert.Equal(original with { Name = "Renamed" }, updated);
        Assert.Equal([7, 8], reader.Loads);
    }

    private ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddStackExchangeRedisCache(options => options.Configuration = redis.ConnectionString);
        services.AddHybridCache();
        return services.BuildServiceProvider();
    }

    private sealed class StopReader : IGtfsCatalogueReader
    {
        public int Snapshot { get; set; } = 7;
        public List<int> Loads { get; } = [];

        public Task<int?> ActiveSnapshotAsync(string feedId, CancellationToken cancellationToken) =>
            Task.FromResult<int?>(Snapshot);

        public Task<IReadOnlyList<GtfsStop>?> ListStopsAsync(int snapshotId, CancellationToken cancellationToken)
        {
            Loads.Add(snapshotId);
            var name = snapshotId == 7 ? "Central" : "Renamed";
            return Task.FromResult<IReadOnlyList<GtfsStop>?>([new GtfsStop("1020453", name, 60.17, 24.94, 0, null)]);
        }

        public Task<IReadOnlyList<GtfsRoute>?> ListRoutesAsync(int snapshotId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<RouteShapesResult?> ListRouteShapesAsync(
            int snapshotId, string routeId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<RouteStopsResult?> ListRouteStopsAsync(
            int snapshotId, string routeId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
