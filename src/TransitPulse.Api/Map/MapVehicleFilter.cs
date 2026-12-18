using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Map;

/// <summary>
/// Drops ferry and rail vehicles from the live map. Both modes stay in Redis and the archive.
/// </summary>
public static class MapVehicleFilter
{
    /// <summary>True for GTFS basic ferry (4) and extended water/ferry types.</summary>
    public static bool IsFerryRouteType(int routeType) =>
        routeType == 4
        || (routeType >= 1000 && routeType < 1100)
        || (routeType >= 1200 && routeType < 1300);

    /// <summary>True for GTFS basic rail (2) and extended railway types.</summary>
    public static bool IsRailRouteType(int routeType) =>
        routeType == 2 || (routeType >= 100 && routeType < 200);

    /// <summary>True when the live map and city snapshot hide this GTFS <c>route_type</c>.</summary>
    public static bool IsOmittedFromLiveMap(int routeType) =>
        IsFerryRouteType(routeType) || IsRailRouteType(routeType);

    /// <summary>
    /// Removes vehicles whose GTFS route is a ferry or train. When the catalogue is missing, the input is unchanged.
    /// Unknown route ids stay on the map.
    /// </summary>
    public static IReadOnlyList<MapVehicle> WithoutOmitted(
        IReadOnlyList<MapVehicle> vehicles,
        IReadOnlyList<GtfsRoute>? routes)
    {
        if (routes is null || routes.Count == 0 || vehicles.Count == 0)
        {
            return vehicles;
        }

        HashSet<string>? omittedRouteIds = null;
        foreach (var route in routes)
        {
            if (!IsOmittedFromLiveMap(route.RouteType))
            {
                continue;
            }

            omittedRouteIds ??= new HashSet<string>(StringComparer.Ordinal);
            omittedRouteIds.Add(route.RouteId);
        }

        if (omittedRouteIds is null)
        {
            return vehicles;
        }

        var kept = new List<MapVehicle>(vehicles.Count);
        foreach (var vehicle in vehicles)
        {
            if (vehicle.RouteId is null || !omittedRouteIds.Contains(vehicle.RouteId))
            {
                kept.Add(vehicle);
            }
        }

        return kept;
    }

    /// <summary>Display mode for a remaining live-map route. Missing or unknown types count as bus.</summary>
    public static string ModeFromRouteType(int? routeType)
    {
        if (routeType is not { } type)
        {
            return "bus";
        }

        if (type == 0 || (type >= 900 && type < 1000))
        {
            return "tram";
        }

        if (type == 1 || (type >= 400 && type < 500))
        {
            return "metro";
        }

        return "bus";
    }
}
