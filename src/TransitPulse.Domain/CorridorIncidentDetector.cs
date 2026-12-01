using System.Globalization;

namespace TransitPulse.Domain;

/// <summary>One warm position sample used by the corridor incident detector.</summary>
/// <param name="FeedId">Source feed, e.g. <c>hsl</c>.</param>
/// <param name="RouteId">GTFS <c>route_id</c>.</param>
/// <param name="VehicleId">Vehicle identity within the feed (for distinct-vehicle thresholds).</param>
/// <param name="Lon">WGS84 longitude.</param>
/// <param name="Lat">WGS84 latitude.</param>
/// <param name="DelaySec">Schedule delay in seconds (positive = late).</param>
/// <param name="ObservedAt">Event time of the sample; UTC.</param>
public readonly record struct RouteDelayObservation(
    string FeedId,
    string RouteId,
    string VehicleId,
    double Lon,
    double Lat,
    int DelaySec,
    DateTimeOffset ObservedAt);

/// <summary>Historical delay stats for one route in the same hour-of-day bucket.</summary>
/// <param name="FeedId">Source feed.</param>
/// <param name="RouteId">GTFS <c>route_id</c>.</param>
/// <param name="MeanDelaySec">Mean of past delays in the baseline window.</param>
/// <param name="StdDevDelaySec">Sample standard deviation; zero when undefined.</param>
/// <param name="SampleCount">How many baseline points contributed.</param>
public readonly record struct RouteDelayBaseline(
    string FeedId,
    string RouteId,
    double MeanDelaySec,
    double StdDevDelaySec,
    int SampleCount);

/// <summary>Thresholds for <see cref="CorridorIncidentDetector"/> (ADR-0019).</summary>
public sealed class CorridorIncidentOptions
{
    /// <summary>Minimum mean delay (seconds) before a route can be elevated.</summary>
    public int MinMeanDelaySec { get; init; } = 180;

    /// <summary>
    /// Absolute mean delay (seconds) used only when the baseline is too thin for a z-score (ADR-0019).
    /// </summary>
    public int AbsoluteDelaySec { get; init; } = 300;

    /// <summary>Minimum z-score of current mean vs baseline mean when the baseline is usable.</summary>
    public double MinZScore { get; init; } = 2.0;

    /// <summary>Minimum baseline samples before z-score is trusted.</summary>
    public int MinBaselineSamples { get; init; } = 20;

    /// <summary>Minimum distinct vehicles on a route in the window (not raw thinned sample count).</summary>
    public int MinObservationsPerRoute { get; init; } = 3;

    /// <summary>Maximum distance between elevated route centroids that still forms one corridor (km).</summary>
    public double MaxCentroidDistanceKm { get; init; } = 2.0;

    /// <summary>Minimum elevated routes in a cluster to open an incident.</summary>
    public int MinElevatedRoutes { get; init; } = 2;

    /// <summary>
    /// UTC bucket for the deterministic incident id. Sliding <c>windowStart</c> is floored to this slot so the same
    /// corridor keeps one id across detector ticks (upsert / alert dedup).
    /// </summary>
    public TimeSpan IdSlot { get; init; } = TimeSpan.FromMinutes(15);
}

/// <summary>A multi-route delay corridor candidate before Digitraffic confirmation.</summary>
/// <param name="Id">Deterministic id for upsert into <c>incidents</c>.</param>
/// <param name="FeedId">Source feed.</param>
/// <param name="RouteIds">Elevated routes in the cluster, sorted.</param>
/// <param name="Lon">Centroid longitude of the elevated observations.</param>
/// <param name="Lat">Centroid latitude of the elevated observations.</param>
/// <param name="StartedAt">Start of the detection window (UTC).</param>
/// <param name="MeanDelaySec">Mean delay across elevated observations.</param>
/// <param name="MaxZScore">Highest route z-score in the cluster (0 when absolute threshold was used).</param>
public sealed record CorridorIncident(
    string Id,
    string FeedId,
    IReadOnlyList<string> RouteIds,
    double Lon,
    double Lat,
    DateTimeOffset StartedAt,
    double MeanDelaySec,
    double MaxZScore);

/// <summary>
/// Finds corridors where several routes are unusually late in the same area (ADR-0019). Pure function: one call sees
/// one window of samples plus baselines; no process state.
/// </summary>
public static class CorridorIncidentDetector
{
    /// <summary>Detects corridor incidents for every feed present in <paramref name="window"/>.</summary>
    /// <param name="window">Recent warm positions with delay.</param>
    /// <param name="baselines">Same-hour baselines keyed by feed/route; missing routes fall back to absolute delay.</param>
    /// <param name="options">Thresholds.</param>
    /// <param name="windowStart">Start of the detection window (becomes <see cref="CorridorIncident.StartedAt"/>).</param>
    public static IReadOnlyList<CorridorIncident> Detect(
        IReadOnlyList<RouteDelayObservation> window,
        IReadOnlyList<RouteDelayBaseline> baselines,
        CorridorIncidentOptions options,
        DateTimeOffset windowStart)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(baselines);
        ArgumentNullException.ThrowIfNull(options);

        var baselineByRoute = baselines.ToDictionary(
            b => (b.FeedId, b.RouteId),
            StringPairComparer.Instance);

        var incidents = new List<CorridorIncident>();
        foreach (var feedGroup in window.GroupBy(o => o.FeedId, StringComparer.Ordinal))
        {
            var elevated = new List<ElevatedRoute>();
            foreach (var routeGroup in feedGroup.GroupBy(o => o.RouteId, StringComparer.Ordinal))
            {
                var samples = routeGroup.ToList();
                var vehicleCount = samples
                    .Select(s => s.VehicleId)
                    .Distinct(StringComparer.Ordinal)
                    .Count();
                if (vehicleCount < options.MinObservationsPerRoute)
                {
                    continue;
                }

                var mean = samples.Average(s => s.DelaySec);
                if (mean < options.MinMeanDelaySec)
                {
                    continue;
                }

                var z = 0d;
                var hasRichBaseline = baselineByRoute.TryGetValue((feedGroup.Key, routeGroup.Key), out var baseline)
                    && baseline.SampleCount >= options.MinBaselineSamples
                    && baseline.StdDevDelaySec > 1e-6;
                if (hasRichBaseline)
                {
                    // ADR-0019: with a usable baseline, only z-score elevates — not the absolute floor.
                    z = (mean - baseline.MeanDelaySec) / baseline.StdDevDelaySec;
                    if (z < options.MinZScore)
                    {
                        continue;
                    }
                }
                else if (mean < options.AbsoluteDelaySec)
                {
                    continue;
                }

                elevated.Add(new ElevatedRoute(
                    routeGroup.Key,
                    samples.Average(s => s.Lon),
                    samples.Average(s => s.Lat),
                    mean,
                    hasRichBaseline ? z : 0d,
                    samples.Count));
            }

            if (elevated.Count < options.MinElevatedRoutes)
            {
                continue;
            }

            incidents.AddRange(Cluster(feedGroup.Key, elevated, options, windowStart));
        }

        return incidents;
    }

    private static IEnumerable<CorridorIncident> Cluster(
        string feedId,
        List<ElevatedRoute> elevated,
        CorridorIncidentOptions options,
        DateTimeOffset windowStart)
    {
        var remaining = elevated.OrderBy(r => r.RouteId, StringComparer.Ordinal).ToList();
        while (remaining.Count >= options.MinElevatedRoutes)
        {
            var seed = remaining[0];
            var cluster = new List<ElevatedRoute> { seed };
            remaining.RemoveAt(0);
            // Single-linkage: grow until no remaining route is within MaxCentroidDistanceKm of any member.
            var grew = true;
            while (grew)
            {
                grew = false;
                for (var i = remaining.Count - 1; i >= 0; i--)
                {
                    var candidate = remaining[i];
                    if (cluster.Any(member =>
                            HaversineKm(member.Lon, member.Lat, candidate.Lon, candidate.Lat)
                            <= options.MaxCentroidDistanceKm))
                    {
                        cluster.Add(candidate);
                        remaining.RemoveAt(i);
                        grew = true;
                    }
                }
            }

            if (cluster.Count < options.MinElevatedRoutes)
            {
                continue;
            }

            cluster.Sort((a, b) => string.CompareOrdinal(a.RouteId, b.RouteId));
            var totalObs = cluster.Sum(c => c.ObservationCount);
            var lon = cluster.Sum(c => c.Lon * c.ObservationCount) / totalObs;
            var lat = cluster.Sum(c => c.Lat * c.ObservationCount) / totalObs;
            var meanDelay = cluster.Sum(c => c.MeanDelaySec * c.ObservationCount) / totalObs;
            var maxZ = cluster.Max(c => c.ZScore);
            var routeIds = cluster.Select(c => c.RouteId).ToArray();
            var slot = FloorToUtcSlot(windowStart, options.IdSlot);
            var id = string.Create(
                CultureInfo.InvariantCulture,
                $"{feedId}/{string.Join('+', routeIds)}/{slot.UtcDateTime:yyyyMMddTHHmm}Z");
            yield return new CorridorIncident(id, feedId, routeIds, lon, lat, windowStart, meanDelay, maxZ);
        }
    }

    /// <summary>Floors a timestamp to a UTC slot so incident ids stay stable across sliding windows.</summary>
    public static DateTimeOffset FloorToUtcSlot(DateTimeOffset value, TimeSpan slot)
    {
        if (slot <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "Id slot must be positive.");
        }

        var utcTicks = value.UtcDateTime.Ticks;
        var floored = new DateTime(utcTicks - (utcTicks % slot.Ticks), DateTimeKind.Utc);
        return new DateTimeOffset(floored);
    }

    /// <summary>Great-circle distance in kilometres between two WGS84 points.</summary>
    public static double HaversineKm(double lon1, double lat1, double lon2, double lat2)
    {
        const double earthKm = 6371.0;
        var dLat = DegreesToRadians(lat2 - lat1);
        var dLon = DegreesToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(DegreesToRadians(lat1)) * Math.Cos(DegreesToRadians(lat2))
            * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * earthKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);

    private readonly record struct ElevatedRoute(
        string RouteId,
        double Lon,
        double Lat,
        double MeanDelaySec,
        double ZScore,
        int ObservationCount);

    private sealed class StringPairComparer : IEqualityComparer<(string, string)>
    {
        public static readonly StringPairComparer Instance = new();

        public bool Equals((string, string) x, (string, string) y) =>
            string.Equals(x.Item1, y.Item1, StringComparison.Ordinal)
            && string.Equals(x.Item2, y.Item2, StringComparison.Ordinal);

        public int GetHashCode((string, string) obj) =>
            HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(obj.Item1),
                StringComparer.Ordinal.GetHashCode(obj.Item2));
    }
}
