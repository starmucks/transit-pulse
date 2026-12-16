using Microsoft.Extensions.Options;
using Npgsql;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Processor;
using TransitPulse.Processor.Kafka;
using TransitPulse.Processor.Schedule;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
// Connection string ConnectionStrings:transitpulse, given by the AppHost; adds Npgsql health check, traces and metrics.
builder.AddNpgsqlDataSource("transitpulse");
// Redis resource named by the AppHost; registers the shared client, health check and telemetry.
builder.AddRedisClient("redis");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<ProcessorKafkaOptions>()
    .BindConfiguration(ProcessorKafkaOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.BootstrapServers), "Kafka:BootstrapServers is required.")
    .Validate(o => o.CommitInterval > TimeSpan.Zero, "Kafka:CommitInterval must be positive.")
    .Validate(o => o.EventTimeSkewPause >= TimeSpan.Zero, "Kafka:EventTimeSkewPause must not be negative.")
    .Validate(o => o.EventTimeSkewResume >= TimeSpan.Zero, "Kafka:EventTimeSkewResume must not be negative.")
    .Validate(
        o => o.EventTimeSkewPause == TimeSpan.Zero || o.EventTimeSkewResume <= o.EventTimeSkewPause,
        "Kafka:EventTimeSkewResume must not exceed Kafka:EventTimeSkewPause.")
    .Validate(o => o.ProcessingAttempts is >= 1 and <= 10, "Kafka:ProcessingAttempts must be within [1, 10].")
    .Validate(
        o => o.AutoOffsetReset is "Earliest" or "Latest",
        "Kafka:AutoOffsetReset must be Earliest or Latest.")
    .ValidateOnStart();
builder.Services.AddOptions<TripScheduleOptions>()
    .BindConfiguration(TripScheduleOptions.SectionName)
    .Validate(
        o =>
        {
            var feeds = o.ResolvedFeeds();
            return feeds.Count > 0
                && feeds.All(feed => !string.IsNullOrWhiteSpace(feed.FeedId))
                && feeds.Select(feed => feed.FeedId).Distinct(StringComparer.Ordinal).Count() == feeds.Count;
        },
        "Schedule needs at least one feed with a unique FeedId (Schedule:Feeds or Schedule:FeedId).")
    .Validate(
        o => o.ResolvedFeeds().All(feed =>
            !string.IsNullOrWhiteSpace(feed.TimeZone) && TimeZoneInfo.TryFindSystemTimeZoneById(feed.TimeZone, out _)),
        "Schedule:TimeZone / Schedule:Feeds:TimeZone must be a known time zone id.")
    .Validate(o => o.RefreshInterval > TimeSpan.Zero, "Schedule:RefreshInterval must be positive.")
    .Validate(o => o.StartupWait >= TimeSpan.Zero, "Schedule:StartupWait must not be negative.")
    .ValidateOnStart();
builder.Services.AddSingleton(provider => new TripScheduleReader(provider.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddSingleton(provider =>
{
    var options = provider.GetRequiredService<IOptions<TripScheduleOptions>>().Value;
    return new CurrentTripSchedule(options.ResolvedFeeds()
        .Select(feed => (feed.FeedId, TimeZoneInfo.FindSystemTimeZoneById(feed.TimeZone))));
});
builder.Services.AddSingleton<ICheckpointBlobStore, RedisCheckpointBlobStore>();
builder.Services.AddSingleton<IProcessorCheckpointStore, ProcessorCheckpointStore>();
builder.Services.AddSingleton<IPositionMessageReader, PositionMessageReader>();
builder.Services.AddSingleton<ICommitBarrier, PassThroughCommitBarrier>();
builder.Services.AddSingleton<ProcessorMetrics>();
// In this order: hosted services start one after another, so the loop finds its topics and its schedule in place.
builder.Services.AddHostedService<ProcessorTopicInitializer>();
builder.Services.AddHostedService<TripScheduleRefresher>();
builder.Services.AddHostedService<PositionConsumer>();

using var host = builder.Build();

// Resolved before running: the host disposes its services when it stops.
var consumer = host.Services.GetServices<IHostedService>().OfType<PositionConsumer>().Single();
await host.RunAsync();

// A failed loop stops the host, which would otherwise exit with 0: the service manager would see a clean stop and not restart it.
return consumer.ExecuteTask is { IsFaulted: true } ? 1 : 0;
