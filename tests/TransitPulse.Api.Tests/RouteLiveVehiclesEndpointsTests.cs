using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using TransitPulse.Api.Map;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Tests;

public sealed class RouteLiveVehiclesEndpointsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Unknown_route_returns_404()
    {
        var catalogue = CreateCatalogue(routes: [new GtfsRoute("1009", "9", "Tram 9", 0)]);
        var viewport = new FakeViewport();

        var result = await RouteLiveVehiclesEndpoints.GetRouteLiveVehiclesAsync(
            "hsl", "missing", catalogue, viewport, Ct);

        Assert.IsType<NotFound>(result);
        Assert.Empty(viewport.Calls);
    }

    [Fact]
    public async Task Known_route_returns_covering_box_count()
    {
        var catalogue = CreateCatalogue(routes: [new GtfsRoute("1009", "9", "Tram 9", 0)]);
        var at = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var viewport = new FakeViewport
        {
            Vehicles =
            [
                new MapVehicle("a", 24.94, 60.17, null, "1009", null, null, at, null, null),
                new MapVehicle("b", 24.95, 60.18, null, "1009", null, null, at, null, null),
            ],
        };

        var result = await RouteLiveVehiclesEndpoints.GetRouteLiveVehiclesAsync(
            "hsl", "1009", catalogue, viewport, Ct);

        var ok = Assert.IsType<Ok<RouteLiveVehiclesResponse>>(result);
        Assert.Equal(2, ok.Value!.Count);
        var call = Assert.Single(viewport.Calls);
        Assert.Equal("hsl", call.FeedId);
        Assert.Equal("1009", call.RouteId);
        Assert.Equal(MapViewportLimits.HelsinkiCoveringBox, call.Box);
        Assert.Equal(MapViewportLimits.MaxVehiclesForCitySnapshot, call.Limit);
    }

    [Fact]
    public async Task Ferry_route_returns_zero_live_vehicles()
    {
        var catalogue = CreateCatalogue(routes: [new GtfsRoute("ferry-1", "F1", "Ferry", 4)]);
        var at = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var viewport = new FakeViewport
        {
            Vehicles =
            [
                new MapVehicle("boat", 24.94, 60.17, null, "ferry-1", null, null, at, null, null),
            ],
        };

        var result = await RouteLiveVehiclesEndpoints.GetRouteLiveVehiclesAsync(
            "hsl", "ferry-1", catalogue, viewport, Ct);

        var ok = Assert.IsType<Ok<RouteLiveVehiclesResponse>>(result);
        Assert.Equal(0, ok.Value!.Count);
    }

    [Fact]
    public async Task Rail_route_returns_zero_live_vehicles()
    {
        var catalogue = CreateCatalogue(routes: [new GtfsRoute("HSL:3001", "A", "Train A", 109)]);
        var at = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var viewport = new FakeViewport
        {
            Vehicles =
            [
                new MapVehicle("train", 24.94, 60.17, null, "HSL:3001", null, null, at, null, null),
            ],
        };

        var result = await RouteLiveVehiclesEndpoints.GetRouteLiveVehiclesAsync(
            "hsl", "HSL:3001", catalogue, viewport, Ct);

        var ok = Assert.IsType<Ok<RouteLiveVehiclesResponse>>(result);
        Assert.Equal(0, ok.Value!.Count);
    }

    private static GtfsCatalogueCache CreateCatalogue(IReadOnlyList<GtfsRoute> routes)
    {
        var reader = new FakeCatalogueReader { ActiveId = 1, Routes = routes };
        var services = new ServiceCollection();
        services.AddHybridCache();
        var hybrid = services.BuildServiceProvider().GetRequiredService<HybridCache>();
        return new GtfsCatalogueCache(reader, hybrid);
    }

    private sealed class FakeCatalogueReader : IGtfsCatalogueReader
    {
        public int? ActiveId { get; init; }
        public IReadOnlyList<GtfsRoute> Routes { get; init; } = [];

        public Task<int?> ActiveSnapshotAsync(string feedId, CancellationToken cancellationToken) =>
            Task.FromResult(ActiveId);

        public Task<IReadOnlyList<GtfsRoute>?> ListRoutesAsync(int snapshotId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GtfsRoute>?>(Routes.ToArray());

        public Task<IReadOnlyList<GtfsStop>?> ListStopsAsync(int snapshotId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GtfsStop>?>(Array.Empty<GtfsStop>());

        public Task<RouteShapesResult?> ListRouteShapesAsync(
            int snapshotId, string routeId, CancellationToken cancellationToken) =>
            Task.FromResult<RouteShapesResult?>(new RouteShapesResult(false, []));

        public Task<RouteStopsResult?> ListRouteStopsAsync(
            int snapshotId, string routeId, CancellationToken cancellationToken) =>
            Task.FromResult<RouteStopsResult?>(new RouteStopsResult(false, []));
    }

    private sealed class FakeViewport : IVehicleViewportReader
    {
        public IReadOnlyList<MapVehicle> Vehicles { get; init; } = [];
        public List<(string FeedId, GeoBoundingBox Box, string? RouteId, int Limit)> Calls { get; } = [];

        public Task<IReadOnlyList<MapVehicle>> ListInBoxAsync(
            string feedId,
            GeoBoundingBox box,
            string? routeId,
            int limit,
            CancellationToken cancellationToken)
        {
            Calls.Add((feedId, box, routeId, limit));
            return Task.FromResult(Vehicles);
        }

        public Task<MapVehicle?> FindAsync(string feedId, string vehicleId, CancellationToken cancellationToken) =>
            Task.FromResult(Vehicles.FirstOrDefault(vehicle => vehicle.VehicleId == vehicleId));
    }
}
