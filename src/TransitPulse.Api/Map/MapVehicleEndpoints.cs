using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Map;

/// <summary>REST lookup of one live vehicle, including ids that contain a slash.</summary>
public static class MapVehicleEndpoints
{
    /// <summary>Maps the live-vehicle lookup onto <paramref name="app"/>.</summary>
    public static IEndpointRouteBuilder MapMapVehicleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/v1").WithTags("Realtime")
            .MapGet("/feeds/{feedId}/vehicle", GetVehicleAsync)
            .WithName("GetMapVehicle")
            .WithSummary("Returns one live map vehicle by id.");

        return app;
    }

    /// <summary>Handler for one live vehicle; public so unit tests can call it with fakes.</summary>
    public static async Task<IResult> GetVehicleAsync(
        string feedId,
        string? vehicleId,
        GtfsCatalogueCache catalogue,
        IVehicleViewportReader viewport,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(vehicleId))
        {
            return TypedResults.BadRequest("vehicleId is required.");
        }

        var routes = await catalogue.GetRoutesAsync(feedId, cancellationToken);
        if (routes is null)
        {
            return TypedResults.NotFound();
        }

        var vehicle = await viewport.FindAsync(feedId, vehicleId, cancellationToken);
        if (vehicle is null || IsOmitted(vehicle, routes))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(vehicle);
    }

    private static bool IsOmitted(MapVehicle vehicle, IReadOnlyList<GtfsRoute> routes)
    {
        if (vehicle.RouteId is null)
        {
            return false;
        }

        foreach (var route in routes)
        {
            if (route.RouteId == vehicle.RouteId)
            {
                return MapVehicleFilter.IsOmittedFromLiveMap(route.RouteType);
            }
        }

        return false;
    }
}
