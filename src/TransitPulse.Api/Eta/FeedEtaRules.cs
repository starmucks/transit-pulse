namespace TransitPulse.Api.Eta;

/// <summary>Feed time zones and live position freshness used by the vehicle and stop ETA paths.</summary>
internal static class FeedEtaRules
{
    /// <summary>Helsinki live forecasts keep the stage 7 thirty-second position age.</summary>
    internal static readonly TimeSpan HelsinkiMaxAge = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Boston and Bergen polls are slower than Helsinki. Sixty seconds covers the Boston
    /// median gap of 16 s and the Bergen p90 gap of 60 s measured on the archive hours.
    /// </summary>
    internal static readonly TimeSpan PolledFeedMaxAge = TimeSpan.FromSeconds(60);

    private static readonly Dictionary<string, TimeZoneInfo> _zones = new(StringComparer.Ordinal)
    {
        ["hsl"] = TimeZoneInfo.FindSystemTimeZoneById("Europe/Helsinki"),
        ["entur-sky"] = TimeZoneInfo.FindSystemTimeZoneById("Europe/Oslo"),
        ["mbta"] = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"),
    };

    /// <summary>Returns the schedule time zone for a supported live feed.</summary>
    internal static bool TryGetZone(string feedId, out TimeZoneInfo zone) => _zones.TryGetValue(feedId, out zone!);

    /// <summary>Maximum observation age accepted by a live forecast for this feed.</summary>
    internal static TimeSpan MaxAge(string feedId) =>
        feedId is "entur-sky" or "mbta" ? PolledFeedMaxAge : HelsinkiMaxAge;
}
