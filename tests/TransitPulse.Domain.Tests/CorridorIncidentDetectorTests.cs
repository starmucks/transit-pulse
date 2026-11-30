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

    private static void AddRoute(
        List<RouteDelayObservation> window,
        string feedId,
        string routeId,
        double lon,
        double lat,
        int delay,
        int count)
    {
        for (var i = 0; i < count; i++)
        {
            window.Add(new RouteDelayObservation(
                feedId, routeId, lon, lat, delay, _windowStart.AddMinutes(i)));
        }
    }
}
