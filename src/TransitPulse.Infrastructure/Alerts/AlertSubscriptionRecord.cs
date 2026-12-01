namespace TransitPulse.Infrastructure.Alerts;

/// <summary>One row in <c>public.alert_subscriptions</c>.</summary>
/// <param name="Id">Stable subscription id.</param>
/// <param name="ChatId">Messenger recipient (Telegram chat id).</param>
/// <param name="FeedId">Feed to watch, e.g. <c>hsl</c>.</param>
/// <param name="RouteId">Required route id that must appear in the incident cluster.</param>
/// <param name="StopId">Optional GTFS stop; when set, incident centroid must be within the match radius.</param>
/// <param name="DaysOfWeek">UTC ISO weekdays 1=Mon … 7=Sun.</param>
/// <param name="WindowStartUtc">Inclusive start of the daily UTC window.</param>
/// <param name="WindowEndUtc">Inclusive end of the daily UTC window (may be before start → spans midnight).</param>
/// <param name="DelayThresholdSec">Notify only when incident mean delay is at least this many seconds.</param>
/// <param name="CreatedAt">Insert time.</param>
public sealed record AlertSubscriptionRecord(
    Guid Id,
    string ChatId,
    string FeedId,
    string RouteId,
    string? StopId,
    IReadOnlyList<int> DaysOfWeek,
    TimeOnly WindowStartUtc,
    TimeOnly WindowEndUtc,
    int DelayThresholdSec,
    DateTimeOffset CreatedAt);
