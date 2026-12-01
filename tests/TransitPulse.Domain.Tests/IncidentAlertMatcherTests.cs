namespace TransitPulse.Domain.Tests;

public sealed class IncidentAlertMatcherTests
{
    private static readonly DateTimeOffset _mondayNoonUtc =
        new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero); // Monday

    [Fact]
    public void Matches_route_day_window_and_threshold()
    {
        var subscription = BaseSubscription();
        var incident = BaseIncident(meanDelaySec: 200);

        Assert.True(IncidentAlertMatcher.Matches(subscription, incident, 0, 0, hasStopCoordinates: false));
    }

    [Fact]
    public void Rejects_when_mean_delay_below_threshold()
    {
        var subscription = BaseSubscription() with { DelayThresholdSec = 300 };
        var incident = BaseIncident(meanDelaySec: 200);

        Assert.False(IncidentAlertMatcher.Matches(subscription, incident, 0, 0, hasStopCoordinates: false));
    }

    [Fact]
    public void Rejects_wrong_route()
    {
        var subscription = BaseSubscription() with { RouteId = "7" };
        var incident = BaseIncident(meanDelaySec: 200);

        Assert.False(IncidentAlertMatcher.Matches(subscription, incident, 0, 0, hasStopCoordinates: false));
    }

    [Fact]
    public void Window_spanning_midnight_includes_late_and_early_hours()
    {
        var subscription = BaseSubscription() with
        {
            WindowStartUtc = new TimeOnly(22, 0),
            WindowEndUtc = new TimeOnly(2, 0),
            DaysOfWeek = [1],
        };
        var late = BaseIncident(meanDelaySec: 200) with
        {
            StartedAt = new DateTimeOffset(2026, 11, 30, 23, 0, 0, TimeSpan.Zero),
        };
        var early = BaseIncident(meanDelaySec: 200) with
        {
            StartedAt = new DateTimeOffset(2026, 11, 30, 1, 0, 0, TimeSpan.Zero),
        };
        var midday = BaseIncident(meanDelaySec: 200);

        Assert.True(IncidentAlertMatcher.Matches(subscription, late, 0, 0, false));
        Assert.True(IncidentAlertMatcher.Matches(subscription, early, 0, 0, false));
        Assert.False(IncidentAlertMatcher.Matches(subscription, midday, 0, 0, false));
    }

    [Fact]
    public void Stop_filter_requires_coordinates_and_radius()
    {
        var subscription = BaseSubscription() with { StopId = "H1234" };
        var incident = BaseIncident(meanDelaySec: 200);

        Assert.False(IncidentAlertMatcher.Matches(subscription, incident, 0, 0, hasStopCoordinates: false));
        Assert.True(IncidentAlertMatcher.Matches(
            subscription,
            incident,
            stopLat: 60.17,
            stopLon: 24.94,
            hasStopCoordinates: true));
        Assert.False(IncidentAlertMatcher.Matches(
            subscription,
            incident,
            stopLat: 61.0,
            stopLon: 25.0,
            hasStopCoordinates: true));
    }

    [Fact]
    public void Dedup_key_format_matches_c4_tests()
    {
        Assert.Equal(
            "incident:hsl/1009+55/20261130T1200Z:chat-1",
            AlertDedupKey.For("hsl/1009+55/20261130T1200Z", "chat-1"));
    }

    [Fact]
    public void Iso_weekday_monday_is_one()
    {
        Assert.Equal(1, IncidentAlertMatcher.ToIsoDayOfWeek(DayOfWeek.Monday));
        Assert.Equal(7, IncidentAlertMatcher.ToIsoDayOfWeek(DayOfWeek.Sunday));
    }

    private static AlertSubscription BaseSubscription() => new(
        ChatId: "chat-1",
        FeedId: "hsl",
        RouteId: "55",
        StopId: null,
        DaysOfWeek: [1],
        WindowStartUtc: new TimeOnly(7, 0),
        WindowEndUtc: new TimeOnly(18, 0),
        DelayThresholdSec: 180);

    private static IncidentAlert BaseIncident(double meanDelaySec) => new(
        Id: "hsl/1009+55/20261130T1200Z",
        FeedId: "hsl",
        RouteIds: ["1009", "55"],
        Lon: 24.94,
        Lat: 60.17,
        StartedAt: _mondayNoonUtc,
        MeanDelaySec: meanDelaySec,
        Title: "Corridor delay",
        Summary: "summary",
        Status: "unconfirmed");
}
