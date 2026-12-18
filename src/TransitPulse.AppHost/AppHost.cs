var builder = DistributedApplication.CreateBuilder(args);

// Explicit secret parameters (values live in user secrets): auto-generated passwords were
// regenerated on every run and no longer matched the one stored in the persistent volume.
var postgresPassword = builder.AddParameter("postgres-password", secret: true);
var redisPassword = builder.AddParameter("redis-password", secret: true);

// timescaledb-ha bundles TimescaleDB and PostGIS. The non-OSS build is required:
// compression and continuous aggregates (brief §6.5) are missing from the -oss tags.
var postgres = builder.AddPostgres("postgres", password: postgresPassword, port: 15432)
    .WithImage("timescale/timescaledb-ha", "pg17.11-ts2.30.2")
    // This image keeps its data under /home/postgres/pgdata, not /var/lib/postgresql/data,
    // so WithDataVolume() would mount the wrong path.
    .WithVolume("transit-pulse-postgres", "/home/postgres/pgdata")
    .WithInitFiles("init")
    .WithContainerRuntimeArgs("--memory=1g")
    .WithLifetime(ContainerLifetime.Persistent);

var database = postgres.AddDatabase("transitpulse");

var redis = builder.AddRedis("redis", port: 16379, password: redisPassword)
    .WithImageTag("8.8.3-alpine")
    // Checkpoints become authoritative before Kafka commits; WAITAOF in the Processor confirms their local fsync.
    .WithArgs("--appendonly", "yes", "--appendfsync", "everysec")
    .WithDataVolume("transit-pulse-redis")
    .WithContainerRuntimeArgs("--memory=256m")
    .WithLifetime(ContainerLifetime.Persistent);

// No Aspire integration exists for Redpanda, and AddKafka() expects the Confluent image's
// configuration, so Redpanda is a plain container with explicit start arguments.
// Two listeners: "internal" for containers on the Aspire network, "external" for processes on the host.
var redpanda = builder.AddContainer("redpanda", "redpandadata/redpanda", "v26.2.4")
    .WithArgs(
        "redpanda", "start",
        // dev-container disables fsync and is local only; production keeps --smp/--memory but not this mode.
        "--mode", "dev-container",
        // Same limits as on the production VPS (brief §6.10).
        "--smp", "1", "--memory", "1G",
        "--kafka-addr", "internal://0.0.0.0:9092,external://0.0.0.0:19092",
        // 127.0.0.1 (not localhost): on Windows localhost often resolves to ::1 while Redpanda listens on IPv4 only
        // (docs/STATUS.md). After metadata, clients reconnect to the advertised address.
        "--advertise-kafka-addr", "internal://redpanda:9092,external://127.0.0.1:19092")
    .WithEndpoint(name: "kafka", port: 19092, targetPort: 19092, scheme: "tcp")
    .WithHttpEndpoint(name: "admin", port: 19644, targetPort: 9644)
    .WithHttpHealthCheck("/v1/status/ready", endpointName: "admin")
    .WithVolume("transit-pulse-redpanda", "/var/lib/redpanda/data")
    // --memory 1G is Redpanda's own allocation; the container needs headroom above it.
    .WithContainerRuntimeArgs("--memory=1536m")
    .WithLifetime(ContainerLifetime.Persistent);

// Host-side Kafka clients must not use localhost (IPv6 ::1); see advertise comment above.
const string kafkaHost = "127.0.0.1:19092";

// Persistent like Redpanda: persistent and session containers live on different Docker networks.
builder.AddContainer("redpanda-console", "redpandadata/console", "v3.12.0")
    .WithEnvironment("KAFKA_BROKERS", "redpanda:9092")
    .WithEnvironment("REDPANDA_ADMINAPI_ENABLED", "true")
    .WithEnvironment("REDPANDA_ADMINAPI_URLS", "http://redpanda:9644")
    .WithHttpEndpoint(port: 18080, targetPort: 8080)
    .WithContainerRuntimeArgs("--memory=256m")
    .WithLifetime(ContainerLifetime.Persistent)
    .WaitFor(redpanda);

// Dual mode: UI can switch live feeds ↔ archive replay via Redis (Demo source endpoints on the API).
var archiveRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "data", "archive"));
builder.AddProject<Projects.TransitPulse_Ingestor>("ingestor")
    .WithReference(redis)
    .WithEnvironment("Archive__RootDirectory", archiveRoot)
    .WithEnvironment("Ingestor__Mode", "dual")
    .WithEnvironment("Demo__InitialSource", "live")
    .WithEnvironment("Replay__From", "2026-11-04T14:00:00Z")
    .WithEnvironment("Replay__To", "2026-11-04T15:00:00Z")
    .WithEnvironment("Replay__Feeds__0", "hsl")
    .WithEnvironment("Replay__Feeds__1", "entur-sky-vm")
    .WithEnvironment("Replay__Feeds__2", "mbta-vp")
    .WithEnvironment("Replay__Speed", "10")
    .WithEnvironment("Kafka__BootstrapServers", kafkaHost)
    .WaitFor(redpanda)
    .WaitFor(redis);

builder.AddProject<Projects.TransitPulse_Processor>("processor")
    .WithReference(database)
    .WithReference(redis)
    .WithEnvironment("Kafka__BootstrapServers", kafkaHost)
    // Local Aspire demos: new group + Latest so the map is not fed a multi-hour backlog (C3 / ADR-0018).
    // Group id bumped when Redis checkpoint trips fall outside the loaded service-day window.
    .WithEnvironment("Kafka__GroupId", "transitpulse-processor-aspire-103")
    .WithEnvironment("Kafka__AutoOffsetReset", "Latest")
    // Stage 4.2: one Processor loads schedules for all three cities (descriptor + GTFS trip_id lookup).
    .WithEnvironment("Schedule__Feeds__0__FeedId", "hsl")
    .WithEnvironment("Schedule__Feeds__0__TimeZone", "Europe/Helsinki")
    .WithEnvironment("Schedule__Feeds__1__FeedId", "entur-sky")
    .WithEnvironment("Schedule__Feeds__1__TimeZone", "Europe/Oslo")
    .WithEnvironment("Schedule__Feeds__2__FeedId", "mbta")
    .WithEnvironment("Schedule__Feeds__2__TimeZone", "America/New_York")
    // Three city schedules exceed the default 30 s first-read wait on a cold Postgres.
    .WithEnvironment("Schedule__StartupWait", "00:02:00")
    .WaitFor(redpanda)
    .WaitFor(database)
    .WaitFor(redis);

// GTFS snapshots as the collector lays them out; GtfsSnapshotDirectory in user secrets points at another copy.
var gtfsSnapshots = builder.Configuration["GtfsSnapshotDirectory"]
    ?? Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "data", "gtfs"));
builder.AddProject<Projects.TransitPulse_Worker>("worker")
    .WithReference(database)
    .WithReference(redis)
    .WithEnvironment("GtfsImport__SnapshotDirectory", gtfsSnapshots)
    // Soft-required: empty keeps LoggingMessengerChannel; set AppHost user-secret Telegram:BotToken for live bot.
    .WithEnvironment("Telegram__BotToken", builder.Configuration["Telegram:BotToken"] ?? "")
    .WithEnvironment("Kafka__BootstrapServers", kafkaHost)
    // Local Aspire demos: new groups + Latest so Redis/Postgres stay on the tip (C3 / ADR-0018).
    .WithEnvironment("Kafka__GroupId", "transitpulse-worker-stop-events-aspire-103")
    .WithEnvironment("Kafka__StopEventsAutoOffsetReset", "Latest")
    .WithEnvironment("Kafka__PositionsGroupId", "transitpulse-worker-positions-aspire")
    .WithEnvironment("Kafka__PositionsAutoOffsetReset", "Latest")
    .WithEnvironment("Kafka__AnomalyGroupId", "transitpulse-worker-anomaly-events-aspire")
    .WithEnvironment("Kafka__AnomalyAutoOffsetReset", "Latest")
    .WaitFor(database)
    .WaitFor(redpanda)
    .WaitFor(redis);

var api = builder.AddProject<Projects.TransitPulse_Api>("api")
    .WithReference(database)
    .WithReference(redis)
    .WithEnvironment("Demo__SourceSwitchEnabled", "true")
    .WithHttpHealthCheck("/health")
    .WaitFor(database)
    .WaitFor(redis);

// Live map (stage 3.6): Vite proxies /api and /hubs to the API. Static dist/ is for Caddy later.
var webRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "web"));
builder.AddViteApp("web", webRoot)
    .WithReference(api)
    .WaitFor(api);

await builder.Build().RunAsync();
