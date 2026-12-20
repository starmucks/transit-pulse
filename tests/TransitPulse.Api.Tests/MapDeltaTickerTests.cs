using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using TransitPulse.Api.Map;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Tests;

public sealed class MapDeltaTickerTests
{
    private static readonly DateTimeOffset _at = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
    private static readonly GeoBoundingBox _boxA = new(24.9, 60.1, 25.0, 60.2);
    private static readonly GeoBoundingBox _boxB = new(24.8, 60.05, 24.9, 60.15);
    private static readonly ServiceProvider _metricsServices =
        new ServiceCollection().AddMetrics().BuildServiceProvider();

    [Fact]
    public async Task Tick_shares_only_identical_queries_and_keeps_each_connections_history()
    {
        var registry = new MapSubscriptionRegistry();
        var first = new MapSubscription("c1", "hsl", _boxA, null);
        registry.Set(first);
        registry.Set(first with { ConnectionId = "c2" });
        registry.Set(first with { ConnectionId = "c3", Box = _boxB });
        registry.Set(first with { ConnectionId = "c4", FeedId = "mbta" });
        registry.Set(first with { ConnectionId = "c5", RouteId = "1009" });
        var hub = new RecordingHubContext();
        var reads = 0;
        var viewport = new FixedViewport([Vehicle("v1", 24.95, 60.15)]) { OnListed = () => reads++ };
        var ticker = CreateTicker(registry, hub, viewport);

        await ticker.TickAsync(TestContext.Current.CancellationToken);
        Assert.Equal(4, reads);
        Assert.Equal(5, hub.Sent.Count);

        hub.Sent.Clear();
        registry.Set(first);
        await ticker.TickAsync(TestContext.Current.CancellationToken);
        Assert.Equal(8, reads);
        var frame = Assert.Single(hub.Sent);
        Assert.Equal("c1", frame.ConnectionId);
        Assert.Equal(2, Assert.IsType<MapVehicleDelta>(frame.Arg).Generation);
    }

    [Fact]
    public async Task Failed_read_does_not_prevent_another_subscriber_from_retrying()
    {
        var registry = new MapSubscriptionRegistry();
        registry.Set(new MapSubscription("c1", "hsl", _boxA, null));
        registry.Set(new MapSubscription("c2", "hsl", _boxA, null));
        var hub = new RecordingHubContext();
        var viewport = new FixedViewport([Vehicle("v1", 24.95, 60.15)]);
        viewport.OnListed = () =>
        {
            viewport.OnListed = null;
            throw new TimeoutException();
        };
        var ticker = CreateTicker(registry, hub, viewport);

        await ticker.TickAsync(TestContext.Current.CancellationToken);
        var first = Assert.Single(hub.Sent);
        hub.Sent.Clear();
        await ticker.TickAsync(TestContext.Current.CancellationToken);
        Assert.NotEqual(first.ConnectionId, Assert.Single(hub.Sent).ConnectionId);
    }

    [Fact]
    public async Task Tick_skips_SendAsync_when_Subscribe_lands_after_CAS()
    {
        var registry = new MapSubscriptionRegistry();
        registry.Set(new MapSubscription("c1", "hsl", _boxA, RouteId: null));
        var generation = Assert.Single(registry.Snapshot()).Generation;

        var hub = new RecordingHubContext();
        var ticker = CreateTicker(registry, hub, [Vehicle("v1", 24.95, 60.15)]);
        ticker.AfterSuccessfulCasForTests = () =>
            registry.Set(new MapSubscription("c1", "hsl", _boxB, RouteId: null));

        await ticker.TickAsync(TestContext.Current.CancellationToken);

        Assert.Empty(hub.Sent);
        Assert.Equal(2L, registry.GetGeneration("c1"));
        Assert.False(registry.IsCurrent("c1", generation));
        Assert.Empty(registry.GetLastSent("c1"));
    }

    [Fact]
    public async Task Subscribe_during_a_shared_read_only_invalidates_the_changed_connection()
    {
        var registry = new MapSubscriptionRegistry();
        registry.Set(new MapSubscription("c1", "hsl", _boxA, RouteId: null));
        registry.Set(new MapSubscription("c2", "hsl", _boxA, RouteId: null));

        var hub = new RecordingHubContext();
        var viewport = new FixedViewport([Vehicle("v1", 24.95, 60.15)])
        {
            OnListed = () => registry.Set(new MapSubscription("c1", "hsl", _boxB, RouteId: null)),
        };
        var ticker = CreateTicker(registry, hub, viewport);

        await ticker.TickAsync(TestContext.Current.CancellationToken);

        Assert.Equal("c2", Assert.Single(hub.Sent).ConnectionId);
        Assert.Contains("v1", registry.GetLastSent("c2").Keys);
        Assert.Equal(2L, registry.GetGeneration("c1"));
        Assert.Empty(registry.GetLastSent("c1"));
    }

    [Fact]
    public async Task Tick_sends_delta_with_generation_when_subscription_is_current()
    {
        var registry = new MapSubscriptionRegistry();
        registry.Set(new MapSubscription("c1", "hsl", _boxA, RouteId: null));
        var generation = Assert.Single(registry.Snapshot()).Generation;

        var hub = new RecordingHubContext();
        var ticker = CreateTicker(registry, hub, [Vehicle("v1", 24.95, 60.15)]);

        await ticker.TickAsync(TestContext.Current.CancellationToken);

        var frame = Assert.Single(hub.Sent);
        Assert.Equal("c1", frame.ConnectionId);
        Assert.Equal(MapDeltaTicker.ClientMethod, frame.Method);
        var delta = Assert.IsType<MapVehicleDelta>(frame.Arg);
        Assert.Equal(generation, delta.Generation);
        Assert.Equal(_at, delta.SentAt);
        Assert.Equal(["v1"], delta.Added.Select(v => v.VehicleId));
        Assert.Contains("v1", registry.GetLastSent("c1").Keys);
    }

    [Fact]
    public async Task Tick_omits_ferry_and_rail_vehicles_when_the_catalogue_marks_the_route()
    {
        var registry = new MapSubscriptionRegistry();
        registry.Set(new MapSubscription("c1", "hsl", _boxA, null));
        var hub = new RecordingHubContext();
        var ticker = CreateTicker(
            registry,
            hub,
            new FixedViewport(
            [
                Vehicle("bus", 24.95, 60.15) with { RouteId = "550" },
                Vehicle("ferry", 24.96, 60.16) with { RouteId = "ferry-1" },
                Vehicle("train", 24.97, 60.17) with { RouteId = "HSL:3001" },
            ]),
            [
                new GtfsRoute("550", "55", "Bus 55", 3),
                new GtfsRoute("ferry-1", "F1", "Ferry", 4),
                new GtfsRoute("HSL:3001", "A", "Train A", 109),
            ]);

        await ticker.TickAsync(TestContext.Current.CancellationToken);
        var delta = Assert.IsType<MapVehicleDelta>(Assert.Single(hub.Sent).Arg);
        Assert.Equal(["bus"], delta.Added.Select(v => v.VehicleId));
    }

    private static MapDeltaTicker CreateTicker(
        MapSubscriptionRegistry registry,
        RecordingHubContext hub,
        IReadOnlyList<MapVehicle> vehicles) =>
        CreateTicker(registry, hub, new FixedViewport(vehicles));

    private static MapDeltaTicker CreateTicker(
        MapSubscriptionRegistry registry,
        RecordingHubContext hub,
        FixedViewport viewport,
        IReadOnlyList<GtfsRoute>? routes = null) =>
        new(
            registry,
            viewport,
            CreateCatalogue(routes),
            hub,
            new MapDeltaMetrics(_metricsServices.GetRequiredService<IMeterFactory>(), TimeProvider.System),
            new FakeTimeProvider(_at),
            NullLogger<MapDeltaTicker>.Instance);

    private static GtfsCatalogueCache CreateCatalogue(IReadOnlyList<GtfsRoute>? routes)
    {
        var reader = new FakeCatalogueReader { ActiveId = routes is null ? null : 1, Routes = routes ?? [] };
        var services = new ServiceCollection();
        services.AddHybridCache();
        var hybrid = services.BuildServiceProvider().GetRequiredService<HybridCache>();
        return new GtfsCatalogueCache(reader, hybrid);
    }

    private static MapVehicle Vehicle(string id, double lon, double lat) =>
        new(id, lon, lat, Bearing: null, RouteId: "1009", TripId: null, DelaySec: null, ObservedAt: _at);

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

    private sealed class FixedViewport(IReadOnlyList<MapVehicle> vehicles) : IVehicleViewportReader
    {
        public Action? OnListed { get; set; }

        public Task<IReadOnlyList<MapVehicle>> ListInBoxAsync(
            string feedId,
            GeoBoundingBox box,
            string? routeId,
            int limit,
            CancellationToken cancellationToken)
        {
            OnListed?.Invoke();
            return Task.FromResult(vehicles);
        }

        public Task<MapVehicle?> FindAsync(string feedId, string vehicleId, CancellationToken cancellationToken) =>
            Task.FromResult(vehicles.FirstOrDefault(vehicle => vehicle.VehicleId == vehicleId));
    }

    private sealed class RecordingHubContext : IHubContext<VehicleMapHub>
    {
        public List<(string ConnectionId, string Method, object? Arg)> Sent { get; } = [];

        public IHubClients Clients => new RecordingClients(Sent);

        public IGroupManager Groups => throw new NotSupportedException();
    }

    private sealed class RecordingClients(List<(string ConnectionId, string Method, object? Arg)> sent) : IHubClients
    {
        public IClientProxy All => throw new NotSupportedException();

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) =>
            throw new NotSupportedException();

        public IClientProxy Client(string connectionId) => new RecordingClient(connectionId, sent);

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        public IClientProxy Group(string groupName) => throw new NotSupportedException();

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
            throw new NotSupportedException();

        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        public IClientProxy User(string userId) => throw new NotSupportedException();

        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    private sealed class RecordingClient(
        string connectionId,
        List<(string ConnectionId, string Method, object? Arg)> sent) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            sent.Add((connectionId, method, args.Length > 0 ? args[0] : null));
            return Task.CompletedTask;
        }
    }
}
