using TransitPulse.Api.Map;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Tests;

public sealed class MapVehicleFilterTests
{
    private static readonly DateTimeOffset _at = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(4, true)]
    [InlineData(1004, true)]
    [InlineData(1008, true)]
    [InlineData(1200, true)]
    [InlineData(3, false)]
    [InlineData(704, false)]
    [InlineData(901, false)]
    [InlineData(2, false)]
    public void Ferry_route_types_match_basic_and_extended_water(int routeType, bool ferry) =>
        Assert.Equal(ferry, MapVehicleFilter.IsFerryRouteType(routeType));

    [Theory]
    [InlineData(2, true)]
    [InlineData(100, true)]
    [InlineData(109, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(0, false)]
    public void Rail_route_types_match_basic_and_extended_railway(int routeType, bool rail) =>
        Assert.Equal(rail, MapVehicleFilter.IsRailRouteType(routeType));

    [Fact]
    public void Without_catalogue_keeps_every_vehicle()
    {
        var vehicles = new[] { Vehicle("boat", "ferry-1") };
        Assert.Same(vehicles, MapVehicleFilter.WithoutOmitted(vehicles, routes: null));
    }

    [Fact]
    public void Drops_ferry_and_rail_route_ids_and_keeps_unknown_routes()
    {
        var kept = MapVehicleFilter.WithoutOmitted(
            [
                Vehicle("bus", "550"),
                Vehicle("boat", "ferry-1"),
                Vehicle("train", "HSL:3001"),
                Vehicle("mystery", "nope"),
            ],
            [
                new GtfsRoute("550", "55", null, 3),
                new GtfsRoute("ferry-1", "F1", null, 1008),
                new GtfsRoute("HSL:3001", "A", null, 109),
            ]);

        Assert.Equal(["bus", "mystery"], kept.Select(v => v.VehicleId));
    }

    private static MapVehicle Vehicle(string id, string routeId) =>
        new(id, 24.94, 60.17, null, routeId, null, null, _at);
}
