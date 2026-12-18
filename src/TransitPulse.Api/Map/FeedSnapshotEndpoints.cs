using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Map;

/// <summary>City-scale live snapshot for the unselected map panel.</summary>
public static class FeedSnapshotEndpoints
{
    /// <summary>Maps feed snapshot routes onto <paramref name="app"/>.</summary>
    public static IEndpointRouteBuilder MapFeedSnapshotEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/v1").WithTags("Realtime")
            .MapGet("/feeds/{feedId}/snapshot", GetFeedSnapshotAsync)
            .WithName("GetFeedSnapshot")
            .WithSummary("Counts live vehicles by mode plus boarding stops and remaining routes.");

        return app;
    }

    /// <summary>Handler for the city snapshot; public so unit tests can call it with fakes.</summary>
    public static async Task<IResult> GetFeedSnapshotAsync(
        string feedId,
        GtfsCatalogueCache catalogue,
        IVehicleViewportReader viewport,
        CancellationToken cancellationToken)
    {
        var routes = await catalogue.GetRoutesAsync(feedId, cancellationToken);
        var stops = await catalogue.GetStopsAsync(feedId, cancellationToken);
        if (routes is null || stops is null)
        {
            return TypedResults.NotFound();
        }

        var routeTypeById = new Dictionary<string, int>(routes.Count, StringComparer.Ordinal);
        var visibleRoutes = 0;
        foreach (var route in routes)
        {
            routeTypeById[route.RouteId] = route.RouteType;
            if (!MapVehicleFilter.IsOmittedFromLiveMap(route.RouteType))
            {
                visibleRoutes++;
            }
        }

        var boardingStops = 0;
        foreach (var stop in stops)
        {
            if (stop.LocationType == 0 && stop.Lat is not null && stop.Lon is not null)
            {
                boardingStops++;
            }
        }

        var vehicles = MapVehicleFilter.WithoutOmitted(
            await viewport.ListInBoxAsync(
                feedId,
                MapViewportLimits.CoveringBoxFor(feedId),
                routeId: null,
                MapViewportLimits.MaxVehiclesForCitySnapshot,
                cancellationToken),
            routes);

        var bus = 0;
        var tram = 0;
        var metro = 0;
        foreach (var vehicle in vehicles)
        {
            int? routeType = vehicle.RouteId is not null && routeTypeById.TryGetValue(vehicle.RouteId, out var type)
                ? type
                : null;
            switch (MapVehicleFilter.ModeFromRouteType(routeType))
            {
                case "tram":
                    tram++;
                    break;
                case "metro":
                    metro++;
                    break;
                default:
                    bus++;
                    break;
            }
        }

        return TypedResults.Ok(new FeedSnapshotResponse(
            vehicles.Count,
            bus,
            tram,
            metro,
            boardingStops,
            visibleRoutes));
    }
}

/// <param name="Vehicles">Live vehicles on remaining modes in the city covering box.</param>
/// <param name="Bus">Vehicles whose route maps to bus (including unknown routes).</param>
/// <param name="Tram">Vehicles whose route maps to tram.</param>
/// <param name="Metro">Vehicles whose route maps to metro.</param>
/// <param name="Stops">Boarding stops (<c>location_type</c> 0) with coordinates.</param>
/// <param name="Routes">Catalogue routes shown on the live map (ferry and rail omitted).</param>
public sealed record FeedSnapshotResponse(
    int Vehicles,
    int Bus,
    int Tram,
    int Metro,
    int Stops,
    int Routes);
