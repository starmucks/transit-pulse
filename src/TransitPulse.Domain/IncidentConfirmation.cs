namespace TransitPulse.Domain;

/// <summary>Status values stored in <c>public.incidents.status</c>.</summary>
public static class IncidentStatuses
{
    /// <summary>Detected; Digitraffic match found (Helsinki only).</summary>
    public const string Confirmed = "confirmed";

    /// <summary>Detected without Digitraffic corroboration (or non-Helsinki feed).</summary>
    public const string Unconfirmed = "unconfirmed";
}

/// <summary>One Digitraffic announcement used only for geographic confirmation.</summary>
/// <param name="SituationId">Digitraffic situation id.</param>
/// <param name="Lon">Point longitude when known.</param>
/// <param name="Lat">Point latitude when known.</param>
/// <param name="ReleaseTime">Release time; UTC.</param>
/// <param name="Title">Optional title for the incident summary.</param>
public readonly record struct TrafficAnnouncementRef(
    string SituationId,
    double? Lon,
    double? Lat,
    DateTimeOffset ReleaseTime,
    string? Title);

/// <summary>Result of Digitraffic confirmation for one corridor candidate.</summary>
/// <param name="Status"><see cref="IncidentStatuses.Confirmed"/> or <see cref="IncidentStatuses.Unconfirmed"/>.</param>
/// <param name="DigitrafficMessageId">Matched situation id when confirmed.</param>
/// <param name="Title">Title to store on the incident row.</param>
/// <param name="Summary">Short summary for operators.</param>
public readonly record struct IncidentConfirmationResult(
    string Status,
    string? DigitrafficMessageId,
    string Title,
    string Summary);

/// <summary>
/// Applies Digitraffic confirmation rules (ADR-0019): only Helsinki can become <c>confirmed</c>; other feeds stay
/// <c>unconfirmed</c>. Pure function over announcement refs.
/// </summary>
public static class IncidentConfirmation
{
    /// <summary>Feed id that may be confirmed with Digitraffic road messages.</summary>
    public const string HelsinkiFeedId = "hsl";

    /// <summary>Builds status, title and summary for one corridor incident.</summary>
    /// <param name="incident">Detected corridor.</param>
    /// <param name="announcements">Active Digitraffic announcements (ignored for non-Helsinki feeds).</param>
    /// <param name="now">Clock used for announcement age.</param>
    /// <param name="maxDistanceKm">Maximum distance from the corridor centroid to an announcement point.</param>
    /// <param name="maxAge">Maximum age of an announcement relative to <paramref name="now"/>.</param>
    public static IncidentConfirmationResult Confirm(
        CorridorIncident incident,
        IReadOnlyList<TrafficAnnouncementRef> announcements,
        DateTimeOffset now,
        double maxDistanceKm,
        TimeSpan maxAge)
    {
        ArgumentNullException.ThrowIfNull(incident);
        ArgumentNullException.ThrowIfNull(announcements);

        var routes = string.Join(", ", incident.RouteIds);
        var baseTitle = $"Corridor delay on {routes}";
        var baseSummary = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Mean delay {incident.MeanDelaySec:0} s across {incident.RouteIds.Count} routes.");

        if (!string.Equals(incident.FeedId, HelsinkiFeedId, StringComparison.Ordinal))
        {
            return new IncidentConfirmationResult(IncidentStatuses.Unconfirmed, null, baseTitle, baseSummary);
        }

        TrafficAnnouncementRef? best = null;
        var bestDistance = double.MaxValue;
        var oldest = now - maxAge;
        foreach (var announcement in announcements)
        {
            if (announcement.Lon is null || announcement.Lat is null || announcement.ReleaseTime < oldest)
            {
                continue;
            }

            var distance = CorridorIncidentDetector.HaversineKm(
                incident.Lon, incident.Lat, announcement.Lon.Value, announcement.Lat.Value);
            if (distance <= maxDistanceKm && distance < bestDistance)
            {
                best = announcement;
                bestDistance = distance;
            }
        }

        if (best is null)
        {
            return new IncidentConfirmationResult(IncidentStatuses.Unconfirmed, null, baseTitle, baseSummary);
        }

        var matched = best.Value;
        var title = string.IsNullOrWhiteSpace(matched.Title) ? baseTitle : matched.Title!;
        var summary = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{baseSummary} Digitraffic {matched.SituationId} ≈ {bestDistance:0.0} km away.");
        return new IncidentConfirmationResult(IncidentStatuses.Confirmed, matched.SituationId, title, summary);
    }
}
