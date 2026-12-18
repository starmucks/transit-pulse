using Microsoft.AspNetCore.SignalR;
using TransitPulse.Infrastructure.Redis;

namespace TransitPulse.Api.Map;

/// <summary>Pushes viewport deltas to each subscribed SignalR connection (ADR-0017 / ADR-0018).</summary>
public sealed partial class MapDeltaTicker(
    MapSubscriptionRegistry registry,
    IVehicleViewportReader viewport,
    GtfsCatalogueCache catalogue,
    IHubContext<VehicleMapHub> hub,
    MapDeltaMetrics metrics,
    TimeProvider time,
    ILogger<MapDeltaTicker> logger) : BackgroundService
{
    /// <summary>SignalR client method name for a delta frame.</summary>
    public const string ClientMethod = "vehicleDelta";

    /// <summary>Map tick period; 100 ms after pipelined Redis reads (C3 Redis→send).</summary>
    private static readonly TimeSpan _period = TimeSpan.FromMilliseconds(100);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_period, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await TickAsync(stoppingToken);
        }
    }

    internal async Task TickAsync(CancellationToken stoppingToken)
    {
        var groups = registry.Snapshot().GroupBy(row =>
            (row.Subscription.FeedId, row.Subscription.Box, row.Subscription.RouteId));
        foreach (var group in groups)
        {
            // Share only successful reads within this tick. Each connection keeps its own generation and delta.
            IReadOnlyList<MapVehicle>? current = null;
            foreach (var (subscription, lastSent, generation) in group)
            {
                stoppingToken.ThrowIfCancellationRequested();
                try
                {
                    if (current is null)
                    {
                        var listed = MapVehicleFilter.WithoutOmitted(
                            await viewport.ListInBoxAsync(
                                group.Key.FeedId, group.Key.Box, group.Key.RouteId,
                                MapViewportLimits.MaxVehiclesForCitySnapshot, stoppingToken),
                            await catalogue.GetRoutesAsync(group.Key.FeedId, stoppingToken));
                        current = listed.Count <= MapViewportLimits.MaxVehiclesPerFrame
                            ? listed
                            : listed.Take(MapViewportLimits.MaxVehiclesPerFrame).ToArray();
                    }

                    await PublishAsync(subscription, lastSent, generation, current, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    metrics.RedisError();
                    LogTickFailed(logger, ex, subscription.ConnectionId);
                }
            }
        }
    }

    private async Task PublishAsync(
        MapSubscription subscription,
        IReadOnlyDictionary<string, MapVehicle> lastSent,
        long generation,
        IReadOnlyList<MapVehicle> current,
        CancellationToken cancellationToken)
    {
        if (current.Count >= MapViewportLimits.MaxVehiclesPerFrame)
        {
            metrics.Truncated();
        }

        var delta = MapDeltaCalculator.Diff(lastSent, current, generation);
        if (delta.Added.Count == 0 && delta.Updated.Count == 0 && delta.Removed.Count == 0)
        {
            // Still CAS last-sent so a mid-tick Subscribe is not overwritten with the old viewport.
            registry.ReplaceLastSent(subscription.ConnectionId, generation, current);
            return;
        }

        // CAS first: a concurrent Subscribe must not be rolled back by writing a stale Entry.
        if (!registry.ReplaceLastSent(subscription.ConnectionId, generation, current))
        {
            return;
        }

        // Tests inject Subscribe here to cover the CAS-ok → IsCurrent-false window.
        AfterSuccessfulCasForTests?.Invoke();

        // Subscribe may have landed after CAS; do not push a delta for the superseded viewport.
        if (!registry.IsCurrent(subscription.ConnectionId, generation))
        {
            return;
        }

        var stamped = delta with { SentAt = time.GetUtcNow() };
        await hub.Clients.Client(subscription.ConnectionId).SendAsync(ClientMethod, stamped, cancellationToken);
        metrics.DeltaPublished(stamped.Added.Count, stamped.Updated.Count, stamped.Removed.Count);
    }

    /// <summary>Test hook: runs after a successful <see cref="MapSubscriptionRegistry.ReplaceLastSent"/>.</summary>
    internal Action? AfterSuccessfulCasForTests { get; set; }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Map tick failed for connection {ConnectionId}")]
    private static partial void LogTickFailed(ILogger logger, Exception exception, string connectionId);
}
