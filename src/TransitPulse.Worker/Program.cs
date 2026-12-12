using Microsoft.Extensions.Options;
using Npgsql;
using StackExchange.Redis;
using Telegram.Bot;
using TransitPulse.Domain;
using TransitPulse.Infrastructure.Alerts;
using TransitPulse.Infrastructure.Anomalies;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Incidents;
using TransitPulse.Infrastructure.Positions;
using TransitPulse.Infrastructure.Redis;
using TransitPulse.Infrastructure.StopEvents;
using TransitPulse.Worker;
using TransitPulse.Worker.Alerts;
using TransitPulse.Worker.Gtfs;
using TransitPulse.Worker.Incidents;
using TransitPulse.Worker.Kafka;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(StopEventStore.MeterName));
// Connection string ConnectionStrings:transitpulse, given by the AppHost; adds Npgsql health check, traces and metrics.
builder.AddNpgsqlDataSource("transitpulse");
// Redis resource named by the AppHost; registers the shared client, health check and telemetry.
builder.AddRedisClient("redis");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<GtfsImportOptions>()
    .BindConfiguration(GtfsImportOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.SnapshotDirectory), "GtfsImport:SnapshotDirectory is required.")
    .Validate(o => o.Interval > TimeSpan.Zero, "GtfsImport:Interval must be positive.")
    .ValidateOnStart();
builder.Services.AddOptions<WorkerKafkaOptions>()
    .BindConfiguration(WorkerKafkaOptions.SectionName)
    .Validate(o => !string.IsNullOrWhiteSpace(o.BootstrapServers), "Kafka:BootstrapServers is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.PositionsGroupId), "Kafka:PositionsGroupId is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.PositionsTopic), "Kafka:PositionsTopic is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.AnomalyGroupId), "Kafka:AnomalyGroupId is required.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.AnomalyEventsTopic), "Kafka:AnomalyEventsTopic is required.")
    .Validate(
        o => !string.Equals(o.GroupId, o.PositionsGroupId, StringComparison.Ordinal),
        "Kafka:PositionsGroupId must differ from Kafka:GroupId.")
    .Validate(
        o => !string.Equals(o.GroupId, o.AnomalyGroupId, StringComparison.Ordinal)
            && !string.Equals(o.PositionsGroupId, o.AnomalyGroupId, StringComparison.Ordinal),
        "Kafka:AnomalyGroupId must differ from Kafka:GroupId and Kafka:PositionsGroupId.")
    .Validate(o => o.CommitInterval > TimeSpan.Zero, "Kafka:CommitInterval must be positive.")
    .Validate(
        o => o.PositionsAutoOffsetReset is "Earliest" or "Latest",
        "Kafka:PositionsAutoOffsetReset must be Earliest or Latest.")
    .Validate(
        o => o.StopEventsAutoOffsetReset is "Earliest" or "Latest",
        "Kafka:StopEventsAutoOffsetReset must be Earliest or Latest.")
    .Validate(
        o => o.AnomalyAutoOffsetReset is "Earliest" or "Latest",
        "Kafka:AnomalyAutoOffsetReset must be Earliest or Latest.")
    .ValidateOnStart();
builder.Services.AddOptions<PositionSinkOptions>()
    .BindConfiguration(PositionSinkOptions.SectionName)
    .Validate(o => o.ThinningInterval > TimeSpan.Zero, "PositionSink:ThinningInterval must be positive.")
    .Validate(o => o.HotThinningInterval > TimeSpan.Zero, "PositionSink:HotThinningInterval must be positive.")
    .Validate(
        o => o.HotThinningInterval <= o.ThinningInterval,
        "PositionSink:HotThinningInterval must be ≤ ThinningInterval.")
    .Validate(o => o.FlushInterval > TimeSpan.Zero, "PositionSink:FlushInterval must be positive.")
    .Validate(o => o.GeoAttributeTtl > TimeSpan.Zero, "PositionSink:GeoAttributeTtl must be positive.")
    .ValidateOnStart();
builder.Services.AddSingleton(provider => new GtfsImporter(provider.GetRequiredService<NpgsqlDataSource>()));
builder.Services.AddOptions<IncidentDetectionOptions>()
    .BindConfiguration(IncidentDetectionOptions.SectionName)
    .Validate(o => o.Interval > TimeSpan.Zero, "IncidentDetection:Interval must be positive.")
    .Validate(o => o.Window > TimeSpan.Zero, "IncidentDetection:Window must be positive.")
    .Validate(o => o.BaselineLookbackDays > 0, "IncidentDetection:BaselineLookbackDays must be positive.")
    .Validate(o => o.MinElevatedRoutes >= 2, "IncidentDetection:MinElevatedRoutes must be ≥ 2.")
    .Validate(o => o.IdSlot > TimeSpan.Zero, "IncidentDetection:IdSlot must be positive.")
    .ValidateOnStart();
builder.Services.AddSingleton<StopEventStore>();
builder.Services.AddSingleton<AnomalyEventStore>();
builder.Services.AddSingleton<IncidentStore>();
builder.Services.AddSingleton<RouteDelaySampleReader>();
builder.Services.AddSingleton<IVehiclePositionStore, VehiclePositionStore>();
builder.Services.AddSingleton<IVehicleGeoStore>(provider => new VehicleGeoStore(
    provider.GetRequiredService<IConnectionMultiplexer>(),
    provider.GetRequiredService<IOptions<PositionSinkOptions>>().Value.GeoAttributeTtl));
builder.Services.AddSingleton<PositionSinkMetrics>();
builder.Services.AddSingleton<AnomalyEventSinkMetrics>();
builder.Services.AddSingleton<DigitrafficAnnouncementClient>();
builder.Services.AddOptions<AlertDispatchOptions>()
    .BindConfiguration(AlertDispatchOptions.SectionName)
    .Validate(o => o.Interval > TimeSpan.Zero, "AlertDispatch:Interval must be positive.")
    .Validate(o => o.BatchSize > 0, "AlertDispatch:BatchSize must be positive.")
    .Validate(o => o.DedupTtl > TimeSpan.Zero, "AlertDispatch:DedupTtl must be positive.")
    .Validate(o => o.ProcessingLease > TimeSpan.Zero, "AlertDispatch:ProcessingLease must be positive.")
    .Validate(o => o.ProcessingLease < o.DedupTtl, "AlertDispatch:ProcessingLease must be < DedupTtl.")
    .Validate(o => o.RetryBaseDelay > TimeSpan.Zero, "AlertDispatch:RetryBaseDelay must be positive.")
    .Validate(o => o.RetryMaxDelay >= o.RetryBaseDelay, "AlertDispatch:RetryMaxDelay must be ≥ RetryBaseDelay.")
    .Validate(o => o.MaxAttempts > 0, "AlertDispatch:MaxAttempts must be positive.")
    .ValidateOnStart();
builder.Services.AddSingleton<AlertOutboxStore>();
builder.Services.AddSingleton<AlertSubscriptionStore>();
builder.Services.AddSingleton<GtfsStopCoordinateReader>();
builder.Services.AddSingleton<GtfsRouteIdResolver>();
builder.Services.AddSingleton<IncidentAlertFanout>();
builder.Services.AddSingleton(provider =>
{
    var options = provider.GetRequiredService<IOptions<AlertDispatchOptions>>().Value;
    return new RedisAlertDedup(
        provider.GetRequiredService<IConnectionMultiplexer>(),
        options.ProcessingLease,
        options.DedupTtl);
});
builder.Services.AddOptions<TelegramOptions>()
    .BindConfiguration(TelegramOptions.SectionName)
    .ValidateOnStart();
var telegramToken = builder.Configuration[$"{TelegramOptions.SectionName}:BotToken"];
if (!string.IsNullOrWhiteSpace(telegramToken))
{
    builder.Services.AddSingleton<ITelegramBotClient>(_ => new TelegramBotClient(telegramToken));
    builder.Services.AddSingleton<IMessengerChannel, TelegramMessengerChannel>();
    builder.Services.AddHostedService<TelegramBotService>();
}
else
{
    builder.Services.AddSingleton<IMessengerChannel, LoggingMessengerChannel>();
}

builder.Services.AddSingleton<AlertDispatcher>();
builder.Services.AddHostedService<GtfsImportService>();
builder.Services.AddHostedService<StopEventSink>();
builder.Services.AddHostedService<AnomalyEventSink>();
builder.Services.AddHostedService<PositionSink>();
builder.Services.AddHostedService<IncidentDetectionService>();
builder.Services.AddHostedService<AlertDispatchService>();

await builder.Build().RunAsync();

