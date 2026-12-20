using Npgsql;
using StackExchange.Redis;
using TransitPulse.Api;
using TransitPulse.Api.Eta;
using TransitPulse.Api.Map;
using TransitPulse.Infrastructure.Database;
using TransitPulse.Infrastructure.Demo;
using TransitPulse.Infrastructure.Gtfs;
using TransitPulse.Infrastructure.Incidents;
using TransitPulse.Infrastructure.Redis;
using TransitPulse.Infrastructure.StopEvents;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(MapDeltaMetrics.MeterName));
// Connection string ConnectionStrings:transitpulse from the AppHost; adds Npgsql health check, traces and metrics.
builder.AddNpgsqlDataSource("transitpulse");
// Registers IDistributedCache on the AppHost Redis resource; HybridCache uses it as L2 automatically.
builder.AddRedisDistributedCache("redis");
// Shared multiplexer for GEO viewport reads and the SignalR backplane (same Redis resource).
builder.AddRedisClient("redis");
builder.Services.AddHybridCache();
builder.Services.AddOpenApi();
var etaBundle = builder.Configuration["Eta:BundleDirectory"];
EtaPredictionService.AddTo(builder.Services, etaBundle);
if (!string.IsNullOrWhiteSpace(etaBundle))
{
    builder.Services.AddHostedService<EtaQualityMonitor>();
}
// Aspire client integrations register checks; this ensures MapHealthChecks has a builder even without them.
builder.Services.AddHealthChecks();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IGtfsCatalogueReader, GtfsCatalogueReader>();
builder.Services.AddSingleton<GtfsCatalogueCache>();
builder.Services.AddSingleton<StopScheduleReader>();
builder.Services.AddSingleton<IStopEventReader, StopEventReader>();
builder.Services.AddSingleton<IPunctualityReader, PunctualityReader>();
builder.Services.AddSingleton<IIncidentReader, IncidentReader>();
builder.Services.AddSingleton<IVehicleViewportReader, VehicleViewportReader>();
builder.Services.AddSingleton<MapSubscriptionRegistry>();
builder.Services.AddSingleton<MapDeltaMetrics>();
builder.Services.AddHostedService<MapDeltaTicker>();
if (builder.Configuration.GetValue("Demo:SourceSwitchEnabled", false))
{
    builder.Services.AddSingleton<DemoSourceStore>();
}

var redisConnection = builder.Configuration.GetConnectionString("redis")
    ?? throw new InvalidOperationException("Connection string 'redis' is required for SignalR backplane.");
builder.Services
    .AddSignalR()
    .AddStackExchangeRedis(redisConnection, options =>
    {
        options.Configuration.ChannelPrefix = RedisChannel.Literal("transitpulse:signalr:");
    });

var app = builder.Build();
// Load the configured bundle before accepting traffic. A missing setting leaves prediction disabled.
if (app.Services.GetService<OnnxEtaModel>() is not null)
{
    await SchemaMigrator.MigrateAsync(app.Services.GetRequiredService<NpgsqlDataSource>(), app.Lifetime.ApplicationStopping);
}

app.MapOpenApi();
app.MapHealthChecks("/health");
app.MapGet("/api/v1/map/activity", (MapDeltaMetrics metrics, MapSubscriptionRegistry registry, HttpResponse response) =>
{
    response.Headers.CacheControl = "no-store";
    return metrics.Activity.Read(registry.Count);
});
app.MapCatalogueEndpoints();
app.MapRealtimeEndpoints();
app.MapRouteLiveVehiclesEndpoints();
app.MapMapVehicleEndpoints();
app.MapFeedSnapshotEndpoints();
app.MapIncidentEndpoints();
app.MapDemoSourceEndpoints();
app.MapGrpcService<EtaPredictionService>();
app.MapEtaQuality();
app.MapVehicleEta();
app.MapStopArrivals();
app.MapHub<VehicleMapHub>("/hubs/vehicles");

await app.RunAsync();

// Exposes the entry assembly to WebApplicationFactory tests without InternalsVisibleTo on the host.
/// <inheritdoc/>
public partial class Program;
