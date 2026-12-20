using TransitPulse.Api.Eta;
using TransitPulse.Domain;

namespace TransitPulse.Api.Tests;

public sealed class VehicleEtaFeatureTests
{
    private static readonly DateTimeOffset _decision = new(2026, 12, 2, 8, 15, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("hsl", "Europe/Helsinki", 30)]
    [InlineData("entur-sky", "Europe/Oslo", 60)]
    [InlineData("mbta", "America/New_York", 60)]
    public void BuildRequest_uses_the_feed_zone_and_freshness(string feedId, string zoneId, int maxAgeSeconds)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var snapshot = Snapshot(feedId, _decision.AddSeconds(-1), arrivalSeconds: 36960);
        var request = VehicleEtaEndpoint.BuildRequest(snapshot, [], _decision);

        Assert.NotNull(request);
        var local = TimeZoneInfo.ConvertTime(_decision, zone);
        Assert.Equal((int)local.TimeOfDay.TotalSeconds, request.Features["local_second_of_day"]);
        Assert.Equal(((int)local.DayOfWeek + 6) % 7, request.Features["local_weekday"]);
        Assert.Equal(
            (ScheduleDeviation.ScheduledAt(new DateOnly(2026, 12, 2), 36960, zone) - _decision).TotalSeconds,
            request.Features["scheduled_arrival_in_s"]);
        Assert.Equal(TimeSpan.FromSeconds(maxAgeSeconds), FeedEtaRules.MaxAge(feedId));
    }

    [Fact]
    public void BuildRequest_keeps_a_forty_second_polled_position_and_drops_the_same_Helsinki_age()
    {
        var observed = _decision.AddSeconds(-40);
        Assert.Null(VehicleEtaEndpoint.BuildRequest(Snapshot("hsl", observed), [], _decision));
        Assert.NotNull(VehicleEtaEndpoint.BuildRequest(Snapshot("mbta", observed), [], _decision));
        Assert.NotNull(VehicleEtaEndpoint.BuildRequest(Snapshot("entur-sky", observed), [], _decision));
        Assert.Null(VehicleEtaEndpoint.BuildRequest(Snapshot("mbta", _decision.AddSeconds(-61)), [], _decision));
    }

    [Fact]
    public void BuildRequest_rejects_an_unknown_feed()
    {
        Assert.False(FeedEtaRules.TryGetZone("unknown", out _));
        Assert.Null(VehicleEtaEndpoint.BuildRequest(Snapshot("unknown", _decision.AddSeconds(-1)), [], _decision));
    }

    private static EnrichedPosition Snapshot(string feedId, DateTimeOffset observed, int arrivalSeconds = 36960) =>
        new(
            new VehiclePosition(feedId, "eta-test/1", "trip", "line", 60.17, 24.94, 8, 90, 15, null, observed),
            new ScheduledProgress("trip", "line", 0, new DateOnly(2026, 12, 2), 100,
                new EnrichedStop("next-stop", 17, arrivalSeconds, arrivalSeconds)),
            15);
}
