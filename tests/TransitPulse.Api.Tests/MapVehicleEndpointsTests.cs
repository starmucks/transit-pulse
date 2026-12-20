using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using TransitPulse.Api.Map;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Tests;

public sealed class MapVehicleEndpointsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Missing_vehicle_id_returns_400()
    {
        var result = await MapVehicleEndpoints.GetVehicleAsync(
            "hsl", " ", CreateCatalogue([new GtfsRoute("1009", "9", "Tram 9", 0)]), new FakeViewport(), new DefaultHttpContext(), Ct);

        Assert.IsType<BadRequest<string>>(result);
    }

    [Fact]
    public async Task Unknown_feed_returns_404()
    {
        var result = await MapVehicleEndpoints.GetVehicleAsync(
            "hsl", "40/466", CreateCatalogue(routes: null), new FakeViewport(), new DefaultHttpContext(), Ct);

        Assert.IsType<NotFound>(result);
    }

    [Fact]
    public async Task Live_vehicle_is_returned_by_id()
    {
        var at = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var viewport = new FakeViewport
        {
            Vehicle = new MapVehicle("40/466", 24.94, 60.17, null, "1009", "trip", 30, at, null, null, "1020453"),
        };

        var result = await MapVehicleEndpoints.GetVehicleAsync(
            "hsl",
            "40/466",
            CreateCatalogue([new GtfsRoute("1009", "9", "Tram 9", 0)]),
            viewport,
            new DefaultHttpContext(),
            Ct);

        var ok = Assert.IsType<Ok<MapVehicle>>(result);
        Assert.Equal("40/466", ok.Value!.VehicleId);
        Assert.Equal(24.94, ok.Value.Lon);
        Assert.Equal("1020453", ok.Value.NextStopId);
    }

    [Fact]
    public async Task Rail_vehicle_is_hidden_from_the_live_map()
    {
        var at = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var viewport = new FakeViewport
        {
            Vehicle = new MapVehicle("train", 24.94, 60.17, null, "HSL:3001", null, null, at, null, null),
        };

        var result = await MapVehicleEndpoints.GetVehicleAsync(
            "hsl",
            "train",
            CreateCatalogue([new GtfsRoute("HSL:3001", "A", "Train A", 109)]),
            viewport,
            new DefaultHttpContext(),
            Ct);

        Assert.IsType<NotFound>(result);
    }

    private static GtfsCatalogueCache CreateCatalogue(IReadOnlyList<GtfsRoute>? routes)
    {
        var reader = new FakeCatalogueReader { ActiveId = routes is null ? null : 1, Routes = routes ?? [] };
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
        public MapVehicle? Vehicle { get; init; }

        public Task<IReadOnlyList<MapVehicle>> ListInBoxAsync(
            string feedId,
            GeoBoundingBox box,
            string? routeId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MapVehicle>>(Vehicle is null ? [] : [Vehicle]);

        public Task<MapVehicle?> FindAsync(string feedId, string vehicleId, CancellationToken cancellationToken) =>
            Task.FromResult(Vehicle?.VehicleId == vehicleId ? Vehicle : null);
    }
}
