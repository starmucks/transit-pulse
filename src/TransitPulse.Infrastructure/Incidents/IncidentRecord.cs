namespace TransitPulse.Infrastructure.Incidents;

/// <summary>One row written to <c>public.incidents</c>.</summary>
/// <param name="Id">Deterministic incident id.</param>
/// <param name="FeedId">Source feed.</param>
/// <param name="Status"><c>confirmed</c> or <c>unconfirmed</c> (and later <c>resolved</c>).</param>
/// <param name="Lon">Centroid longitude.</param>
/// <param name="Lat">Centroid latitude.</param>
/// <param name="StartedAt">Detection window start; hypertable time.</param>
/// <param name="UpdatedAt">Last detector update; UTC.</param>
/// <param name="Title">Short operator title.</param>
/// <param name="Summary">Longer explanation.</param>
/// <param name="DigitrafficMessageId">Matched Digitraffic situation id when confirmed.</param>
/// <param name="MeanDelaySec">Mean delay across elevated observations (alert matching).</param>
/// <param name="RouteIds">Elevated route ids in the corridor cluster.</param>
public sealed record IncidentRecord(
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
