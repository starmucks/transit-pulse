using TransitPulse.Infrastructure.Incidents;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api;

/// <summary>REST for corridor incidents (stage 5.6).</summary>
public static class IncidentEndpoints
{
    /// <summary>How far back <c>started_at</c> is searched when the client omits <c>since</c>.</summary>
    public static readonly TimeSpan DefaultLookback = TimeSpan.FromHours(6);

    /// <summary>Maximum age of a detector update, allowing three default detector intervals.</summary>
    public static readonly TimeSpan ActiveUpdateWindow = TimeSpan.FromMinutes(6);

    private const int DefaultLimit = 100;
    private const int MaxLimit = 200;

    /// <summary>Maps incident routes onto <paramref name="app"/>.</summary>
    public static IEndpointRouteBuilder MapIncidentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/api/v1").WithTags("Incidents")
            .MapGet("/feeds/{feedId}/incidents", ListIncidentsAsync)
            .WithName("ListIncidents")
            .WithSummary("Lists active corridor incidents for one feed, optionally inside a bounding box.");

        return app;
    }

    /// <summary>Handler for incident list; public so unit tests can call it with fakes.</summary>
    public static async Task<IResult> ListIncidentsAsync(
        string feedId,
        double? west,
        double? south,
        double? east,
        double? north,
        DateTimeOffset? since,
        int? limit,
        GtfsCatalogueCache catalogue,
        IIncidentReader incidents,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        // Unknown feed / no active GTFS snapshot → 404 (same gate as catalogue reads).
        var routes = await catalogue.GetRoutesAsync(feedId, cancellationToken);
        if (routes is null)
        {
            return TypedResults.NotFound();
        }

        GeoBoundingBox? bbox = null;
        var boxParts = new[] { west, south, east, north };
        if (boxParts.Any(part => part is not null))
        {
            if (boxParts.Any(part => part is null))
            {
                return TypedResults.BadRequest(
                    "Bounding box requires west, south, east and north together.");
            }

            var box = new GeoBoundingBox(west!.Value, south!.Value, east!.Value, north!.Value);
            if (!box.IsWellFormed)
            {
                return TypedResults.BadRequest(
                    "Bounding box must be finite with west < east and south < north.");
            }

            bbox = box;
        }

        var now = time.GetUtcNow();
        var startedSince = since ?? now - DefaultLookback;
        var take = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
        var rows = await incidents.ListActiveAsync(
            feedId, startedSince, now - ActiveUpdateWindow, bbox, take, cancellationToken);
        return TypedResults.Ok(rows.Select(ToResponse).ToArray());
    }

    private static IncidentResponse ToResponse(IncidentRecord row) =>
        new(
            row.Id,
            row.FeedId,
            row.Status,
            row.Lon,
            row.Lat,
            row.StartedAt,
            row.UpdatedAt,
            row.Title,
            row.Summary,
            row.DigitrafficMessageId,
            row.MeanDelaySec,
            row.RouteIds);
}

/// <summary>HTTP contract for one corridor incident.</summary>
/// <param name="Id">Deterministic incident id.</param>
/// <param name="FeedId">Source feed.</param>
/// <param name="Status"><c>candidate</c>, <c>confirmed</c>, or <c>unconfirmed</c>.</param>
/// <param name="Lon">Centroid longitude.</param>
/// <param name="Lat">Centroid latitude.</param>
/// <param name="StartedAt">Detection window start (UTC).</param>
/// <param name="UpdatedAt">Last detector update (UTC).</param>
/// <param name="Title">Short operator title.</param>
/// <param name="Summary">Longer explanation.</param>
/// <param name="DigitrafficMessageId">Matched Digitraffic situation id when confirmed.</param>
/// <param name="MeanDelaySec">Mean delay across elevated observations.</param>
/// <param name="RouteIds">Elevated route ids in the corridor cluster.</param>
public sealed record IncidentResponse(
    string Id,
    string FeedId,
    string Status,
    double Lon,
    double Lat,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt,
    string Title,
    string Summary,
    string? DigitrafficMessageId,
    double MeanDelaySec,
    IReadOnlyList<string> RouteIds);
