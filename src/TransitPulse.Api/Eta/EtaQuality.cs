using Npgsql;
using TransitPulse.Infrastructure.Eta;

namespace TransitPulse.Api.Eta;

internal static class EtaQualityEndpoint
{
    public static void MapEtaQuality(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/api/v1/eta/quality", async (
            DateTimeOffset? asOf, TimeProvider time, IEtaPredictionStore store, CancellationToken ct) =>
        {
            var cutoff = (asOf ?? time.GetUtcNow()).ToUniversalTime();
            return new { asOf = cutoff, windowSeconds = 3600, groups = await store.ReadQualityAsync(cutoff, ct) };
        });
}

internal sealed partial class EtaQualityMonitor(
    IEtaPredictionStore store, TimeProvider time, ILogger<EtaQualityMonitor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var firing = new HashSet<(string FeedId, string ModelVersion)>();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var current = new HashSet<(string FeedId, string ModelVersion)>();
                foreach (var group in await store.ReadQualityAsync(time.GetUtcNow(), stoppingToken))
                {
                    var key = (group.FeedId, group.ModelVersion);
                    if (group.Degraded && current.Add(key) && !firing.Contains(key))
                    {
                        LogDegraded(group.FeedId, group.ModelVersion, group.ScheduleDistinctArrivals,
                            group.Schedule.ModelMaeSeconds, group.Schedule.BaselineMaeSeconds);
                    }
                }

                firing = current;
            }
            catch (NpgsqlException e)
            {
                LogUnavailable(e);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "ETA degraded for {FeedId}/{ModelVersion}: model MAE {ModelMaeSeconds}s, schedule MAE {ScheduleMaeSeconds}s, {Samples} paired arrivals")]
    private partial void LogDegraded(string feedId, string modelVersion, long samples, double? modelMaeSeconds, double? scheduleMaeSeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ETA quality could not be checked")]
    private partial void LogUnavailable(Exception exception);
}
