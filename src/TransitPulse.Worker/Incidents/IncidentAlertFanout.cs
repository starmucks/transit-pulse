using TransitPulse.Domain;
using TransitPulse.Infrastructure.Alerts;
using TransitPulse.Infrastructure.Gtfs;

namespace TransitPulse.Worker.Incidents;

/// <summary>
/// Matches active subscriptions to a detected incident and enqueues outbox rows (stage 5.5). Delivery still goes through
/// alert dispatch / Redis / <see cref="IMessengerChannel"/>.
/// </summary>
internal sealed partial class IncidentAlertFanout(
    AlertSubscriptionStore subscriptions,
    AlertOutboxStore outbox,
    GtfsStopCoordinateReader stops,
    TimeProvider timeProvider,
    ILogger<IncidentAlertFanout> logger)
{
    /// <summary>Enqueues at most one outbox intent per matching subscription (idempotent on dedup key).</summary>
    public async Task<int> EnqueueMatchesAsync(IncidentAlert incident, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(incident);
        var rows = await subscriptions.ListByFeedAsync(incident.FeedId, cancellationToken);
        if (rows.Count == 0)
        {
            return 0;
        }

        var now = timeProvider.GetUtcNow();
        var enqueued = 0;
        foreach (var row in rows)
        {
            var subscription = new AlertSubscription(
                row.ChatId,
                row.FeedId,
                row.RouteId,
                row.StopId,
                row.DaysOfWeek,
                row.WindowStartUtc,
                row.WindowEndUtc,
                row.DelayThresholdSec);

            double stopLat = 0;
            double stopLon = 0;
            var hasStop = false;
            if (subscription.StopId is not null)
            {
                var coords = await stops.TryGetAsync(subscription.FeedId, subscription.StopId, cancellationToken);
                if (coords is { } point)
                {
                    stopLat = point.Lat;
                    stopLon = point.Lon;
                    hasStop = true;
                }
            }

            if (!IncidentAlertMatcher.Matches(subscription, incident, stopLat, stopLon, hasStop))
            {
                continue;
            }

            var dedup = AlertDedupKey.For(incident.Id, subscription.ChatId);
            var body = $"{incident.Title}\n{incident.Summary}";
            if (await outbox.EnqueueAsync(dedup, subscription.ChatId, body, now, cancellationToken))
            {
                enqueued++;
                LogEnqueued(incident.Id, subscription.ChatId, dedup);
            }
        }

        return enqueued;
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Alert outbox enqueued incident={IncidentId} chat={ChatId} dedup={DedupKey}")]
    private partial void LogEnqueued(string incidentId, string chatId, string dedupKey);
}
