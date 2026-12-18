using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Map;

/// <summary>REST count of live vehicles on one route across the city covering box.</summary>
public static class RouteLiveVehiclesEndpoints
{
    /// <summary>Maps route live-vehicle routes onto <paramref name="app"/>.</summary>
    public static IEndpointRouteBuilder MapRouteLiveVehiclesEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/v1").WithTags("Realtime")
            .MapGet("/feeds/{feedId}/routes/{routeId}/vehicles", GetRouteLiveVehiclesAsync)
            .WithName("GetRouteLiveVehicles")
            .WithSummary("Counts live vehicles on one route in the city covering box (hot map).");

        return app;
    }

    /// <summary>Handler for route live vehicles; public so unit tests can call it with fakes.</summary>
    public static async Task<IResult> GetRouteLiveVehiclesAsync(
        string feedId,
        string routeId,
        GtfsCatalogueCache catalogue,
        IVehicleViewportReader viewport,
        CancellationToken cancellationToken)
    {
        var routes = await catalogue.GetRoutesAsync(feedId, cancellationToken);
        if (routes is null || routes.All(r => r.RouteId != routeId))
        {
            return TypedResults.NotFound();
        }

        var box = MapViewportLimits.CoveringBoxFor(feedId);
        var vehicles = MapVehicleFilter.WithoutOmitted(
            await viewport.ListInBoxAsync(
                feedId,
                box,
                routeId,
                MapViewportLimits.MaxVehiclesForCitySnapshot,
                cancellationToken),
            routes);

        return TypedResults.Ok(new RouteLiveVehiclesResponse(vehicles.Count));
    }
}

/// <param name="Count">Vehicles currently on the hot map for this route (city covering box).</param>
public sealed record RouteLiveVehiclesResponse(int Count);
