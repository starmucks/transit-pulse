using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Map;

/// <summary>Demo guards for SignalR map subscriptions (ADR-0017).</summary>
public static class MapViewportLimits
{
    /// <summary>Maximum longitude or latitude span in degrees (~55 km).</summary>
    public const double MaxSpanDegrees = 0.5d;

    /// <summary>Maximum vehicles included in one delta frame.</summary>
    public const int MaxVehiclesPerFrame = 500;

    /// <summary>
    /// Covering-box GEO cap for the city snapshot REST read. Larger than one map frame so
    /// Helsinki totals are not truncated at <see cref="MaxVehiclesPerFrame"/>.
    /// </summary>
    public const int MaxVehiclesForCitySnapshot = 20_000;

    /// <summary>
    /// Covering box for HSL / Helsinki when the client subscribes by <c>routeId</c> only
    /// (GEO needs a box; route filter is applied after the hash join). May exceed
    /// <see cref="MaxSpanDegrees"/> — only used on the server route-only path.
    /// </summary>
    public static readonly GeoBoundingBox HelsinkiCoveringBox = new(24.5, 60.1, 25.3, 60.4);

    /// <summary>Covering box for Entur Skyss / Bergen (route-only Subscribe).</summary>
    public static readonly GeoBoundingBox BergenCoveringBox = new(5.0, 60.2, 5.7, 60.55);

    /// <summary>Covering box for MBTA / Greater Boston (route-only Subscribe).</summary>
    public static readonly GeoBoundingBox BostonCoveringBox = new(-71.4, 42.1, -70.7, 42.55);

    /// <summary>Validates a subscription and returns the GEO box to query.</summary>
    /// <param name="bbox">Client viewport; when omitted, a feed covering box is used.</param>
    /// <param name="routeId">Optional route filter applied after the GEO join.</param>
    /// <param name="feedId">Selects the covering box when <paramref name="bbox"/> is absent.</param>
    /// <exception cref="ArgumentException">When the bbox is incomplete or exceeds limits.</exception>
    public static GeoBoundingBox ResolveBox(GeoBoundingBox? bbox, string? routeId, string? feedId = null)
    {
        var hasBox = bbox is { } b && b.IsWellFormed;
        var hasRoute = !string.IsNullOrWhiteSpace(routeId);
        if (!hasBox && !hasRoute)
        {
            // Zoomed-out city view: the client omits the oversized viewport and asks for the feed cover.
            return CoveringBoxFor(feedId);
        }

        if (hasBox)
        {
            var box = bbox!.Value;
            if (box.LonSpan > MaxSpanDegrees || box.LatSpan > MaxSpanDegrees)
            {
                throw new ArgumentException(
                    $"Bounding box span must be at most {MaxSpanDegrees.ToString(System.Globalization.CultureInfo.InvariantCulture)} degrees in latitude and longitude.");
            }

            return box;
        }

        return CoveringBoxFor(feedId);
    }

    /// <summary>City-scale GEO box for route-only subscriptions (by normalized feed id).</summary>
    public static GeoBoundingBox CoveringBoxFor(string? feedId) =>
        feedId?.Trim().ToLowerInvariant() switch
        {
            "entur-sky" => BergenCoveringBox,
            "mbta" => BostonCoveringBox,
            _ => HelsinkiCoveringBox,
        };
}
