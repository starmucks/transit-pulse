namespace TransitPulse.Domain;

/// <summary>
/// Pure subscription matching for corridor incidents. Stop proximity uses <see cref="GeoDistance"/> when the caller
/// supplies stop coordinates (looked up from GTFS outside this type).
/// </summary>
public static class IncidentAlertMatcher
{
    /// <summary>Maximum distance from incident centroid to a subscribed stop.</summary>
    public const double StopMatchRadiusMetres = 750;

    /// <summary>
    /// Returns whether <paramref name="subscription"/> should receive a notification for <paramref name="incident"/>.
    /// </summary>
    /// <param name="subscription">User filters.</param>
    /// <param name="incident">Detected corridor incident.</param>
    /// <param name="stopLat">Stop latitude when <see cref="AlertSubscription.StopId"/> is set; otherwise ignored.</param>
    /// <param name="stopLon">Stop longitude when stop is set; otherwise ignored.</param>
    /// <param name="hasStopCoordinates">
    /// <see langword="true"/> when stop coords were resolved. A stop-filtered subscription without coordinates never
    /// matches (fail closed).
    /// </param>
    public static bool Matches(
        AlertSubscription subscription,
        IncidentAlert incident,
        double stopLat,
        double stopLon,
        bool hasStopCoordinates)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(incident);

        if (!string.Equals(subscription.FeedId, incident.FeedId, StringComparison.Ordinal))
        {
            return false;
        }

        if (!incident.RouteIds.Contains(subscription.RouteId, StringComparer.Ordinal))
        {
            return false;
        }

        if (incident.MeanDelaySec < subscription.DelayThresholdSec)
        {
            return false;
        }

        var utc = incident.StartedAt.UtcDateTime;
        var isoDay = ToIsoDayOfWeek(utc.DayOfWeek);
        if (!subscription.DaysOfWeek.Contains(isoDay))
        {
            return false;
        }

        if (!InDailyWindow(TimeOnly.FromDateTime(utc), subscription.WindowStartUtc, subscription.WindowEndUtc))
        {
            return false;
        }

        if (subscription.StopId is null)
        {
            return true;
        }

        if (!hasStopCoordinates)
        {
            return false;
        }

        return GeoDistance.Metres(incident.Lat, incident.Lon, stopLat, stopLon) <= StopMatchRadiusMetres;
    }

    /// <summary>UTC ISO weekday: Monday=1 … Sunday=7.</summary>
    public static int ToIsoDayOfWeek(DayOfWeek day) => ((int)day + 6) % 7 + 1;

    /// <summary>
    /// Inclusive daily window. When <paramref name="start"/> &gt; <paramref name="end"/> the window spans midnight.
    /// </summary>
    public static bool InDailyWindow(TimeOnly value, TimeOnly start, TimeOnly end)
    {
        if (start <= end)
        {
            return value >= start && value <= end;
        }

        return value >= start || value <= end;
    }
}
