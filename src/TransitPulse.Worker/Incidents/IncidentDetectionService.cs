using Microsoft.Extensions.Options;
using Npgsql;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Incidents;

namespace TransitPulse.Worker.Incidents;

/// <summary>
/// Periodically samples warm delays, detects multi-route corridors, confirms Helsinki candidates with Digitraffic, and
/// upserts <c>incidents</c> (ADR-0019).
/// </summary>
internal sealed partial class IncidentDetectionService(
    IOptions<IncidentDetectionOptions> options,
    NpgsqlDataSource dataSource,
    RouteDelaySampleReader samples,
    IncidentStore store,
    DigitrafficAnnouncementClient digitraffic,
    IncidentAlertFanout alertFanout,
    TimeProvider timeProvider,
    ILogger<IncidentDetectionService> logger) : BackgroundService
{
    private readonly IncidentDetectionOptions _options = options.Value;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var applied = await SchemaMigrator.MigrateAsync(dataSource, stoppingToken);
        LogMigrated(applied.Count == 0 ? "none" : string.Join(", ", applied));

        using var timer = new PeriodicTimer(_options.Interval, timeProvider);
        // Run once immediately so Aspire demos do not wait a full interval for the first tick.
        await TickAsync(stoppingToken);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await TickAsync(stoppingToken);
        }
    }

    private async Task TickAsync(CancellationToken stoppingToken)
    {
        try
        {
            var now = timeProvider.GetUtcNow();
            var windowStart = now - _options.Window;
            var window = await samples.ReadWindowAsync(windowStart, now, stoppingToken);
            if (window.Count == 0)
            {
                return;
            }

            var baselines = await samples.ReadBaselinesAsync(windowStart, now, _options.BaselineLookbackDays, stoppingToken);
            var detectorOptions = new CorridorIncidentOptions
            {
                MinMeanDelaySec = _options.MinMeanDelaySec,
                AbsoluteDelaySec = _options.AbsoluteDelaySec,
                MinZScore = _options.MinZScore,
                MinBaselineSamples = _options.MinBaselineSamples,
                MinObservationsPerRoute = _options.MinObservationsPerRoute,
                MaxCentroidDistanceKm = _options.MaxCentroidDistanceKm,
                MinElevatedRoutes = _options.MinElevatedRoutes,
                IdSlot = _options.IdSlot,
            };
            var candidates = CorridorIncidentDetector.Detect(window, baselines, detectorOptions, windowStart);
            if (candidates.Count == 0)
            {
                return;
            }

            IReadOnlyList<TrafficAnnouncementRef> announcements = [];
            if (candidates.Any(c => string.Equals(c.FeedId, IncidentConfirmation.HelsinkiFeedId, StringComparison.Ordinal)))
            {
                announcements = await digitraffic.FetchAsync(
                    _options.DigitrafficUrl, _options.DigitrafficUser, stoppingToken);
            }

            foreach (var candidate in candidates)
            {
                var confirmation = IncidentConfirmation.Confirm(
                    candidate,
                    announcements,
                    now,
                    _options.DigitrafficMaxDistanceKm,
                    _options.DigitrafficMaxAge);
                await store.UpsertAsync(
                    new IncidentRecord(
                        candidate.Id,
                        candidate.FeedId,
                        confirmation.Status,
                        candidate.Lon,
                        candidate.Lat,
                        candidate.StartedAt,
                        now,
                        confirmation.Title,
                        confirmation.Summary,
                        confirmation.DigitrafficMessageId,
                        candidate.MeanDelaySec,
                        candidate.RouteIds),
                    stoppingToken);
                await alertFanout.EnqueueMatchesAsync(
                    new IncidentAlert(
                        candidate.Id,
                        candidate.FeedId,
                        candidate.RouteIds,
                        candidate.Lon,
                        candidate.Lat,
                        candidate.StartedAt,
                        candidate.MeanDelaySec,
                        confirmation.Title,
                        confirmation.Summary,
                        confirmation.Status),
                    stoppingToken);
                LogIncident(candidate.FeedId, candidate.Id, confirmation.Status, candidate.RouteIds.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogTickFailed(ex.GetType().Name, ex.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema migrations applied: {Applied}")]
    private partial void LogMigrated(string applied);

    [LoggerMessage(Level = LogLevel.Information, Message = "Incident {FeedId}/{Id} status={Status} routes={RouteCount}")]
    private partial void LogIncident(string feedId, string id, string status, int routeCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Incident detection tick failed: {ErrorType}: {Reason}")]
    private partial void LogTickFailed(string errorType, string reason);
}
