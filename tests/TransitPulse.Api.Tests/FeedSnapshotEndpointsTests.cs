using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using TransitPulse.Api.Map;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Tests;

public sealed class FeedSnapshotEndpointsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Missing_catalogue_returns_404()
    {
        var result = await FeedSnapshotEndpoints.GetFeedSnapshotAsync(
            "hsl",
            CreateCatalogue(activeId: null, routes: [], stops: []),
            new FakeViewport(),
            Ct);

        Assert.IsType<NotFound>(result);
    }

    [Fact]
    public async Task Counts_remaining_modes_and_catalogue_totals()
    {
        var catalogue = CreateCatalogue(
            activeId: 1,
            routes:
            [
                new GtfsRoute("550", "55", "Bus", 3),
                new GtfsRoute("1009", "9", "Tram", 0),
                new GtfsRoute("M1", "M1", "Metro", 1),
                new GtfsRoute("ferry-1", "F1", "Ferry", 4),
                new GtfsRoute("HSL:3001", "A", "Train", 109),
            ],
            stops:
            [
                new GtfsStop("s1", "Stop", 60.17, 24.94, 0, null),
                new GtfsStop("st1", "Station", 60.17, 24.94, 1, null),
                new GtfsStop("s2", "No coords", null, null, 0, null),
            ]);
        var at = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var viewport = new FakeViewport
        {
            Vehicles =
            [
                new MapVehicle("bus", 24.94, 60.17, null, "550", null, null, at, null, null),
                new MapVehicle("tram", 24.95, 60.18, null, "1009", null, null, at, null, null),
                new MapVehicle("metro", 24.96, 60.19, null, "M1", null, null, at, null, null),
                new MapVehicle("boat", 24.97, 60.20, null, "ferry-1", null, null, at, null, null),
                new MapVehicle("train", 24.98, 60.21, null, "HSL:3001", null, null, at, null, null),
                new MapVehicle("mystery", 24.99, 60.22, null, "unknown", null, null, at, null, null),
            ],
        };

        var result = await FeedSnapshotEndpoints.GetFeedSnapshotAsync("hsl", catalogue, viewport, Ct);

        var ok = Assert.IsType<Ok<FeedSnapshotResponse>>(result);
        Assert.Equal(4, ok.Value!.Vehicles);
        Assert.Equal(2, ok.Value.Bus);
        Assert.Equal(1, ok.Value.Tram);
        Assert.Equal(1, ok.Value.Metro);
        Assert.Equal(1, ok.Value.Stops);
        Assert.Equal(3, ok.Value.Routes);
        var call = Assert.Single(viewport.Calls);
        Assert.Equal(MapViewportLimits.HelsinkiCoveringBox, call.Box);
        Assert.Null(call.RouteId);
        Assert.Equal(MapViewportLimits.MaxVehiclesForCitySnapshot, call.Limit);
    }

    private static GtfsCatalogueCache CreateCatalogue(
        int? activeId,
        IReadOnlyList<GtfsRoute> routes,
        IReadOnlyList<GtfsStop> stops)
    {
        var reader = new FakeCatalogueReader { ActiveId = activeId, Routes = routes, Stops = stops };
        var services = new ServiceCollection();
        services.AddHybridCache();
        var hybrid = services.BuildServiceProvider().GetRequiredService<HybridCache>();
        return new GtfsCatalogueCache(reader, hybrid);
    }

    private sealed class FakeCatalogueReader : IGtfsCatalogueReader
    {
        public int? ActiveId { get; init; }
        public IReadOnlyList<GtfsRoute> Routes { get; init; } = [];
        public IReadOnlyList<GtfsStop> Stops { get; init; } = [];

        public Task<int?> ActiveSnapshotAsync(string feedId, CancellationToken cancellationToken) =>
            Task.FromResult(ActiveId);

        public Task<IReadOnlyList<GtfsRoute>?> ListRoutesAsync(int snapshotId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GtfsRoute>?>(Routes.ToArray());

        public Task<IReadOnlyList<GtfsStop>?> ListStopsAsync(int snapshotId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GtfsStop>?>(Stops.ToArray());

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
