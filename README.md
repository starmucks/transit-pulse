# Transit Pulse

Real-time public transport monitoring on open data from Helsinki (HSL), Bergen (Entur / Skyss) and Boston (MBTA).

## Status

Stage 7 brings versioned next-stop arrival predictions to the Helsinki map. The public demo is designed to run on demand with archive replay. [Stage 7 acceptance](docs/stages/stage-7.md#stage-acceptance) · [ETA results](docs/stages/stage-6.md#published-helsinki-holdout-results) · [Architecture decision](docs/adr/0016-run-the-public-demo-on-demand-with-archive-replay.md) · [Project progress](docs/progress.md)

The [local k6 run](docs/benchmarks.md#map-and-api-load) reached 60 concurrent
map subscriptions and 20 HTTP readers. At that step HTTP p95 was 49 ms
and the p95 interval between map updates was 1.19 s.

## What works today

- **ETA replay** compares the trained model, HSL Trip Updates and schedule plus delay for one archived vehicle. [Run the replay](web/README.md#helsinki-eta-replay)
- **Helsinki vehicle cards** request next-stop forecasts from the enabled ETA model. [API development notes](src/TransitPulse.Api/README.md#internal-eta-prediction)
- **Stop cards** list GTFS timetable calls and matching Helsinki model forecasts with source timestamps. Recent observed events appear separately. [Map documentation](web/README.md)

- **Ingestor** (.NET 10, Native AOT) receives eleven HTTP/MQTT feeds: vehicle positions of the three cities, official arrival predictions, service alerts, weather and Digitraffic traffic announcements. Every response is archived as received, in hourly Parquet + zstd files, so normalization can be re-run after a fix. A separate `hsl-stop` MQTT feed archives HSL’s own arrival/departure events as ground truth.
- Three adapters turn MQTT JSON, incremental SIRI XML and GTFS-Realtime protobuf into one `VehiclePosition` and publish it to the Kafka topic `positions.raw`, keyed by vehicle.
- **Worker** imports GTFS schedule snapshots into Postgres (versioned partitions) and upserts stop events from `events.stop` into `stop_events`.
- **Processor** matches each position to its scheduled trip and route shape (HSL descriptors or GTFS `trip_id` for Bergen/Boston), detects stop arrivals/departures/passes, enriches delay, and emits bunching anomalies. Multi-feed `Schedule:Feeds` loads `hsl`, `entur-sky` and `mbta`. State is checkpointed in Redis before Kafka offsets are committed; a kill/restart leaves the same `stop_events`. Unprocessable records go to a DLQ.
- **Replay** plays the archive back through the same pipeline at ×1…×50 or as fast as possible; a CI regression compares a tram-9 hour slice to golden stop events.
- Measured weekday peak: HSL ~1,540 MQTT messages/s, ~1,240 published positions/s across the three cities. Stop detection vs HSL ground truth and live Processor lag are in [docs/benchmarks.md](docs/benchmarks.md).
- **Live map** (local Aspire + `web/`): Helsinki / Bergen / Boston switcher, vehicles over SignalR, stop arrivals, route and **city** punctuality comparison. Source→map latency on 2026-11-27 after C3 cuts: **p50 402 ms / p95 1.22 s** (n=2 000; method in [docs/benchmarks.md](docs/benchmarks.md)). Demo script: [docs/demo-stage-3.md](docs/demo-stage-3.md). Compose replay scaffold: [docs/demo-compose.md](docs/demo-compose.md). Stage 4 notes: [docs/releases/v0.4.md](docs/releases/v0.4.md).
- **Incidents and alerts**: open **Incidents** on the map to locate affected corridors, see their delay and check confirmation status. Configure a Telegram bot token for local subscriptions and delivery. A PostgreSQL outbox and Redis deduplication prevent a redelivered alert from sending a second notification. [Local Worker setup](src/TransitPulse.Worker/README.md) · [Stage 5 notes](docs/releases/v0.5.md)

![Live Helsinki map](docs/images/live-map-helsinki.png)

## Data sources

| City | Operator | Format | Delivery |
|---|---|---|---|
| Helsinki | HSL | JSON (High-Frequency Positioning) | MQTT push |
| Bergen | Entur / Skyss | SIRI-VM XML | Incremental HTTP pull |
| Boston | MBTA | GTFS-Realtime protobuf | Full-snapshot HTTP pull |

All three are normalized into one model, so a new city means a new adapter only. Licences, attribution and access rules: [docs/data-sources.md](docs/data-sources.md).

Transit data: © HSL ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)) · contains data under the Norwegian licence for Open Government data ([NLOD](https://data.norge.no/nlod/en/2.0)) distributed by Entur · MassDOT/MBTA (not affiliated or endorsed) · Fintraffic / digitraffic.fi (CC BY 4.0) · weather data by Open-Meteo.com (CC BY 4.0). Data has been processed and normalized by Transit Pulse.

## Build and test

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```shell
dotnet build TransitPulse.slnx
dotnet test --solution TransitPulse.slnx
```

## Run locally

Requires Docker. The AppHost starts PostgreSQL (TimescaleDB + PostGIS), Redis, Redpanda and Redpanda Console; the dashboard opens at https://localhost:17100.

```shell
dotnet dev-certs https --trust
dotnet user-secrets set "Parameters:postgres-password" "<value>" --project src/TransitPulse.AppHost
dotnet user-secrets set "Parameters:redis-password" "<value>" --project src/TransitPulse.AppHost
dotnet run --project src/TransitPulse.AppHost
```

The Postgres password is written into the data volume on first start. To change it later, also remove the volume: `docker volume rm transit-pulse-postgres` (this deletes local data).

The AppHost also runs the Ingestor in `full` mode (archives to `data/archive/`, publishes to `positions.raw`), the **Processor** (enriched positions, stop events, anomalies), the **Worker** (GTFS import and `StopEventSink`), the **API**, and the Vite **web** live map (MapLibre + SignalR). Topics are visible in Redpanda Console. Frontend details: [web/README.md](web/README.md).

### Ingestor modes and archive tools

`Ingestor:Mode` selects what the Ingestor does:

| Mode | What it does |
|---|---|
| `archive` (default) | Collects all feeds into the raw archive; no Kafka. This is how the collector server runs. |
| `full` | Archive plus normalization and publishing to `positions.raw`. |
| `replay` | Reads `Replay:From` … `Replay:To` from the archive and publishes positions at `Replay:Speed` (0 = as fast as possible, or 1–50); optional `Replay:Feeds` limits the feeds. |
| `dual` | Aspire/demo only: live feeds and replay in one process; Redis + `/api/v1/demo/source` switch which set runs. |

Archive tools (run the Ingestor with these arguments; dates are UTC days, the second one exclusive):

```shell
dotnet run --project src/TransitPulse.Ingestor -- --stats data/archive
dotnet run --project src/TransitPulse.Ingestor -- --profile data/archive 2026-10-22 2026-10-29
dotnet run --project src/TransitPulse.Ingestor -- --profile-positions data/archive 2026-10-22 2026-10-29
```

Deploying the collector to a Linux server (systemd, Native AOT binary): scripts in [deploy/collector/](deploy/collector/), starting with `publish.sh` and `install.sh`.

## Documentation

- [Project brief](PROJECT_BRIEF.md) (in Russian): goals, architecture, work plan.
- [Stage specifications](docs/stages/).
- [Architecture decisions](docs/adr/).
- [Benchmarks](docs/benchmarks.md): measured numbers with method.

## License

[MIT](LICENSE)
