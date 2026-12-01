namespace TransitPulse.Domain.Tests;

public sealed class CorridorIncidentDetectorTests
{
    private static readonly DateTimeOffset _windowStart = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly CorridorIncidentOptions _options = new();

    [Fact]
    public void Detect_requires_two_nearby_elevated_routes()
    {
        var window = new List<RouteDelayObservation>();
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 400, count: 4);
        AddRoute(window, "hsl", "55", lon: 24.945, lat: 60.172, delay: 380, count: 4);

        var incidents = CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart);

        var incident = Assert.Single(incidents);
        Assert.Equal("hsl", incident.FeedId);
        Assert.Equal(["1009", "55"], incident.RouteIds);
        Assert.Contains("1009+55", incident.Id, StringComparison.Ordinal);
    }

    [Fact]
    public void Detect_ignores_a_single_elevated_route()
    {
        var window = new List<RouteDelayObservation>();
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 500, count: 5);

        Assert.Empty(CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart));
    }

    [Fact]
    public void Detect_does_not_merge_routes_far_apart()
    {
        var window = new List<RouteDelayObservation>();
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 400, count: 4);
        AddRoute(window, "hsl", "55", lon: 25.10, lat: 60.30, delay: 400, count: 4);

        Assert.Empty(CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart));
    }

    [Fact]
    public void Detect_uses_z_score_when_baseline_is_rich()
    {
        var window = new List<RouteDelayObservation>();
        // Mean 200 s is below AbsoluteDelaySec 300 but z vs mean 50 / std 20 = 7.5.
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 200, count: 4);
        AddRoute(window, "hsl", "55", lon: 24.945, lat: 60.172, delay: 200, count: 4);
        var baselines = new RouteDelayBaseline[]
        {
            new("hsl", "1009", MeanDelaySec: 50, StdDevDelaySec: 20, SampleCount: 40),
            new("hsl", "55", MeanDelaySec: 40, StdDevDelaySec: 15, SampleCount: 40),
        };

        var incident = Assert.Single(
            CorridorIncidentDetector.Detect(window, baselines, _options, _windowStart));
        Assert.True(incident.MaxZScore >= 2.0);
    }

    [Fact]
    public void Detect_does_not_use_absolute_floor_when_baseline_is_rich()
    {
        var window = new List<RouteDelayObservation>();
        // Mean 400 ≥ AbsoluteDelaySec, but z vs 390/50 = 0.2 < MinZScore.
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 400, count: 4);
        AddRoute(window, "hsl", "55", lon: 24.945, lat: 60.172, delay: 400, count: 4);
        var baselines = new RouteDelayBaseline[]
        {
            new("hsl", "1009", MeanDelaySec: 390, StdDevDelaySec: 50, SampleCount: 40),
            new("hsl", "55", MeanDelaySec: 390, StdDevDelaySec: 50, SampleCount: 40),
        };

        Assert.Empty(CorridorIncidentDetector.Detect(window, baselines, _options, _windowStart));
    }

    [Fact]
    public void Detect_keeps_the_same_id_when_window_start_slides_inside_one_slot()
    {
        var window = new List<RouteDelayObservation>();
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 400, count: 4);
        AddRoute(window, "hsl", "55", lon: 24.945, lat: 60.172, delay: 380, count: 4);

        var first = Assert.Single(
            CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart));
        var second = Assert.Single(
            CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart.AddMinutes(10)));

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("hsl/1009+55/20261130T1200Z", first.Id);
    }

    [Fact]
    public void Detect_changes_id_when_window_start_crosses_the_id_slot()
    {
        var window = new List<RouteDelayObservation>();
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 400, count: 4);
        AddRoute(window, "hsl", "55", lon: 24.945, lat: 60.172, delay: 380, count: 4);

        var first = Assert.Single(
            CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart));
        var later = Assert.Single(
            CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart.AddMinutes(15)));

        Assert.NotEqual(first.Id, later.Id);
        Assert.Equal("hsl/1009+55/20261130T1215Z", later.Id);
    }

    [Fact]
    public void Detect_ignores_many_samples_from_one_vehicle()
    {
        var window = new List<RouteDelayObservation>();
        // Warm thinning can yield ≥3 samples from a single vehicle; that must not elevate the route.
        AddRoute(window, "hsl", "1009", lon: 24.94, lat: 60.17, delay: 400, count: 6, distinctVehicles: 1);
        AddRoute(window, "hsl", "55", lon: 24.945, lat: 60.172, delay: 400, count: 6, distinctVehicles: 1);

        Assert.Empty(CorridorIncidentDetector.Detect(window, baselines: [], _options, _windowStart));
    }

    [Fact]
    public void Detect_merges_a_chain_of_nearby_routes_with_single_linkage()
    {
        // A near B, B near C, A far from C — seed-only clustering would drop C; single-linkage keeps all three.
        var window = new List<RouteDelayObservation>();
        AddRoute(window, "hsl", "1009", lon: 24.940, lat: 60.170, delay: 400, count: 3);
        AddRoute(window, "hsl", "55", lon: 24.955, lat: 60.175, delay: 400, count: 3);
        AddRoute(window, "hsl", "22", lon: 24.970, lat: 60.180, delay: 400, count: 3);

        var options = new CorridorIncidentOptions { MaxCentroidDistanceKm = 1.2 };
        var incident = Assert.Single(
            CorridorIncidentDetector.Detect(window, baselines: [], options, _windowStart));

        Assert.Equal(["1009", "22", "55"], incident.RouteIds);
    }

    [Fact]
    public void Confirm_marks_helsinki_confirmed_when_announcement_is_near()
    {
        var incident = new CorridorIncident(
            "id", "hsl", ["1009", "55"], 24.94, 60.17, _windowStart, MeanDelaySec: 400, MaxZScore: 3);
        var announcements = new TrafficAnnouncementRef[]
        {
            new("GUID1", 24.941, 60.171, _windowStart.AddMinutes(-10), "Onnettomuus"),
        };

        var result = IncidentConfirmation.Confirm(
            incident, announcements, _windowStart.AddMinutes(15), maxDistanceKm: 3, maxAge: TimeSpan.FromHours(6));

        Assert.Equal(IncidentStatuses.Confirmed, result.Status);
        Assert.Equal("GUID1", result.DigitrafficMessageId);
        Assert.Equal("Onnettomuus", result.Title);
    }

    [Fact]
    public void Confirm_leaves_non_helsinki_unconfirmed_even_with_nearby_announcement()
    {
        var incident = new CorridorIncident(
            "id", "mbta", ["Red"], -71.06, 42.36, _windowStart, MeanDelaySec: 400, MaxZScore: 0);
        var announcements = new TrafficAnnouncementRef[]
        {
            new("GUID1", -71.06, 42.36, _windowStart, "Accident"),
        };

        var result = IncidentConfirmation.Confirm(
            incident, announcements, _windowStart, maxDistanceKm: 3, maxAge: TimeSpan.FromHours(6));

        Assert.Equal(IncidentStatuses.Unconfirmed, result.Status);
        Assert.Null(result.DigitrafficMessageId);
    }

    [Fact]
    public void Confirm_leaves_helsinki_unconfirmed_when_announcement_is_too_old_or_has_no_point()
    {
        var incident = new CorridorIncident(
            "id", "hsl", ["1009", "55"], 24.94, 60.17, _windowStart, MeanDelaySec: 400, MaxZScore: 3);
        var now = _windowStart.AddHours(1);
        var announcements = new TrafficAnnouncementRef[]
        {
            new("GUID-OLD", 24.94, 60.17, now - TimeSpan.FromHours(7), "Stale"),
            new("GUID-NULL", null, null, now - TimeSpan.FromMinutes(5), "No geometry"),
        };

        var result = IncidentConfirmation.Confirm(
            incident, announcements, now, maxDistanceKm: 3, maxAge: TimeSpan.FromHours(6));

        Assert.Equal(IncidentStatuses.Unconfirmed, result.Status);
        Assert.Null(result.DigitrafficMessageId);
    }

    private static void AddRoute(
        List<RouteDelayObservation> window,
        string feedId,
        string routeId,
        double lon,
        double lat,
        int delay,
        int count,
        int? distinctVehicles = null)
    {
        var vehicles = Math.Max(1, distinctVehicles ?? count);
        for (var i = 0; i < count; i++)
        {
            var vehicleId = $"{routeId}-v{i % vehicles}";
            window.Add(new RouteDelayObservation(
                feedId, routeId, vehicleId, lon, lat, delay, _windowStart.AddMinutes(i)));
        }
    }
}
