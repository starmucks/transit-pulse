using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Incidents;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Tests;

public sealed class IncidentEndpointsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset _now = new(2026, 12, 3, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Incidents_return_404_when_catalogue_has_no_snapshot()
    {
        var catalogue = CreateCatalogue(activeId: null);
        var incidents = new FakeIncidents();

        var result = await IncidentEndpoints.ListIncidentsAsync(
            "hsl", west: null, south: null, east: null, north: null,
            since: null, limit: null, catalogue, incidents, Clock(), Ct);

        Assert.IsType<NotFound>(result);
        Assert.Empty(incidents.Calls);
    }

    [Fact]
    public async Task Incidents_return_empty_array_when_the_feed_has_none()
    {
        var catalogue = CreateCatalogue(routes: [new GtfsRoute("1009", "9", "Test", 0)]);
        var incidents = new FakeIncidents();

        var result = await IncidentEndpoints.ListIncidentsAsync(
            "hsl", west: null, south: null, east: null, north: null,
            since: null, limit: null, catalogue, incidents, Clock(), Ct);

        var ok = Assert.IsType<Ok<IncidentResponse[]>>(result);
        Assert.Empty(ok.Value!);
        var call = Assert.Single(incidents.Calls);
        Assert.Equal(_now - IncidentEndpoints.DefaultLookback, call.Since);
        Assert.Equal(_now - IncidentEndpoints.ActiveUpdateWindow, call.UpdatedSince);
        Assert.Null(call.Bbox);
        Assert.Equal(100, call.Limit);
    }

    [Fact]
    public async Task Incidents_pass_bbox_since_and_limit()
    {
        var catalogue = CreateCatalogue(routes: [new GtfsRoute("1009", "9", "Test", 0)]);
        var since = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var row = Sample(since);
        var incidents = new FakeIncidents { Rows = [row] };

        var result = await IncidentEndpoints.ListIncidentsAsync(
            "hsl", west: 24.9, south: 60.1, east: 25.0, north: 60.2,
            since, limit: 3, catalogue, incidents, Clock(), Ct);

        var ok = Assert.IsType<Ok<IncidentResponse[]>>(result);
        Assert.Equal(row.Id, Assert.Single(ok.Value!).Id);
        Assert.Equal(["1009", "55"], ok.Value![0].RouteIds);
        var call = Assert.Single(incidents.Calls);
        Assert.Equal(since, call.Since);
        Assert.Equal(new GeoBoundingBox(24.9, 60.1, 25.0, 60.2), call.Bbox);
        Assert.Equal(3, call.Limit);
    }

    [Fact]
    public async Task Incidents_reject_a_partial_bounding_box()
    {
        var catalogue = CreateCatalogue(routes: [new GtfsRoute("1009", "9", "Test", 0)]);
        var incidents = new FakeIncidents();

        var result = await IncidentEndpoints.ListIncidentsAsync(
            "hsl", west: 24.9, south: null, east: null, north: null,
            since: null, limit: null, catalogue, incidents, Clock(), Ct);

        Assert.IsType<BadRequest<string>>(result);
        Assert.Empty(incidents.Calls);
    }

    private static IncidentRecord Sample(DateTimeOffset started) =>
        new(
            "hsl/1009+55/20261203T1200Z",
            "hsl",
            "unconfirmed",
            24.94,
            60.17,
            started,
            started.AddMinutes(5),
            "Corridor delay",
            "Two routes late",
            DigitrafficMessageId: null,
            MeanDelaySec: 240,
            RouteIds: ["1009", "55"]);

    private static FakeTimeProvider Clock() => new(_now);

    private static GtfsCatalogueCache CreateCatalogue(
        IReadOnlyList<GtfsRoute>? routes = null,
        int? activeId = 1)
    {
        var reader = new FakeCatalogueReader
        {
            ActiveId = activeId,
            Routes = routes ?? [],
        };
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
            Task.FromResult<IReadOnlyList<GtfsStop>?>([]);

        public Task<RouteShapesResult?> ListRouteShapesAsync(
            int snapshotId, string routeId, CancellationToken cancellationToken) =>
            Task.FromResult<RouteShapesResult?>(new RouteShapesResult(false, []));

        public Task<RouteStopsResult?> ListRouteStopsAsync(
            int snapshotId, string routeId, CancellationToken cancellationToken) =>
            Task.FromResult<RouteStopsResult?>(new RouteStopsResult(false, []));
    }

    private sealed class FakeIncidents : IIncidentReader
    {
        public IReadOnlyList<IncidentRecord> Rows { get; init; } = [];

        public ConcurrentBag<(string FeedId, DateTimeOffset Since, DateTimeOffset UpdatedSince, GeoBoundingBox? Bbox, int Limit)> Calls { get; } = [];

        public Task<IReadOnlyList<IncidentRecord>> ListActiveAsync(
            string feedId,
            DateTimeOffset startedSince,
            DateTimeOffset updatedSince,
            GeoBoundingBox? bbox,
            int limit,
            CancellationToken cancellationToken)
        {
            Calls.Add((feedId, startedSince, updatedSince, bbox, limit));
            return Task.FromResult(Rows);
        }
    }
}
