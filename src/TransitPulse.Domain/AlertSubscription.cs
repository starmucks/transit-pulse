namespace TransitPulse.Domain;

/// <summary>Messenger-agnostic alert subscription filters (stage 5.5).</summary>
/// <param name="ChatId">Recipient address for <see cref="IMessengerChannel"/>.</param>
/// <param name="FeedId">Feed to watch.</param>
/// <param name="RouteId">Required route that must appear in the incident cluster.</param>
/// <param name="StopId">Optional stop; when set, centroid must be within the match radius of that stop.</param>
/// <param name="DaysOfWeek">UTC ISO weekdays 1=Mon … 7=Sun.</param>
/// <param name="WindowStartUtc">Inclusive start of the daily UTC window.</param>
/// <param name="WindowEndUtc">Inclusive end of the daily UTC window.</param>
/// <param name="DelayThresholdSec">Minimum incident mean delay to notify.</param>
public sealed record AlertSubscription(
    string ChatId,
    string FeedId,
    string RouteId,
    string? StopId,
    IReadOnlyList<int> DaysOfWeek,
    TimeOnly WindowStartUtc,
    TimeOnly WindowEndUtc,
    int DelayThresholdSec);

/// <summary>Incident facts needed to match subscriptions (no messenger types).</summary>
/// <param name="Id">Deterministic incident id.</param>
/// <param name="FeedId">Source feed.</param>
/// <param name="RouteIds">Elevated routes in the corridor.</param>
/// <param name="Lon">Centroid longitude.</param>
/// <param name="Lat">Centroid latitude.</param>
/// <param name="StartedAt">Incident window start (UTC).</param>
/// <param name="MeanDelaySec">Mean delay across elevated observations.</param>
/// <param name="Title">Short title for the notification body.</param>
/// <param name="Summary">Longer explanation for the notification body.</param>
/// <param name="Status"><c>confirmed</c> / <c>unconfirmed</c> / …</param>
public sealed record IncidentAlert(
    string Id,
    string FeedId,
    IReadOnlyList<string> RouteIds,
    double Lon,
    double Lat,
    DateTimeOffset StartedAt,
    double MeanDelaySec,
    string Title,
    string Summary,
    string Status);

/// <summary>Stable outbox / Redis dedup key for one incident → one recipient (C4).</summary>
public static class AlertDedupKey
{
    /// <summary>Formats <c>incident:{incidentId}:{recipient}</c>.</summary>
    public static string For(string incidentId, string recipient)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(incidentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(recipient);
        return $"incident:{incidentId}:{recipient}";
    }
}
