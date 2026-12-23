<p align="right"><strong>English</strong> · <a href="README.ru.md">Русский</a></p>

# Transit Pulse

Real-time public transport monitoring for Helsinki, Bergen and Boston. Three incompatible live feeds become one pipeline: a raw archive, stream processing, a live map, arrival forecasts and corridor incidents.

[![CI](https://github.com/starmucks/transit-pulse/actions/workflows/ci.yml/badge.svg)](https://github.com/starmucks/transit-pulse/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)

![Live Helsinki map with delay colours, city totals and the incident count](docs/images/readme-helsinki-en.png)

Every throughput, latency and accuracy figure on this page was measured. The method, the machine and the date sit next to the number in [docs/benchmarks.md](docs/benchmarks.md) and the stage notes.

## Screens

![Selected bus with the next stop and the model forecast beside schedule plus delay](docs/images/readme-vehicle-en.png)

A selected vehicle stays centred. The card names the next stop and, while the model bundle is enabled, shows the versioned forecast next to schedule plus current delay.

![Archive replay of Helsinki route 70, with the journal comparing the model and both baselines](docs/images/readme-replay-en.png)

The replay opens paused on an archived trip. The journal records what the vehicle did, what the model saw, and where the model was closer than schedule plus delay and the official forecast.

![Corridor incident on routes 105 and U, with mean delay and confirmation status](docs/images/readme-incident-en.png)

An incident is a corridor, not one late vehicle. The panel shows the routes, the mean delay and whether a nearby traffic announcement confirmed it.

## What it does

- **Live map.** Helsinki, Bergen and Boston share one map. Vehicles arrive over SignalR, coloured by delay. A stop card shows the timetable and recent observed calls. A vehicle card shows the next stop and, when a model bundle is enabled, a versioned arrival forecast.
- **Three feed styles, one model.** Helsinki pushes MQTT JSON, Bergen sends incremental SIRI-VM XML, and Boston returns GTFS-Realtime protobuf. A new city is a new adapter. The Processor, API and map stay unchanged.
- **Stops, delay and bunching.** The Processor matches each position to a scheduled trip, detects arrivals, departures and passes, and flags vehicles of the same route that have closed up.
- **Archive and replay.** Every response is stored as received, in hourly Parquet files. The same pipeline can replay that archive, so a fix can be checked without the live feeds.
- **ETA replay.** Five archived trips compare the model, the official forecast and schedule plus current delay, then show the observed arrival. [How to open a replay](web/README.md#eta-replay).
- **Incidents and alerts.** A corridor is flagged when several routes are unusually late together. Helsinki can be confirmed by a nearby traffic announcement. Telegram delivery uses an outbox, so a redelivered alert does not send a second message.

## Architecture

```mermaid
flowchart TB
  feeds["Open feeds<br/>HSL MQTT JSON · Entur SIRI-VM XML · MBTA GTFS-RT"]
  ingestor["Ingestor · .NET 10 Native AOT<br/>normalize, deduplicate, archive"]
  archive[("Hourly Parquet + zstd")]
  bus["Redpanda · positions.raw"]
  processor["Processor<br/>trip match, stops, delay, bunching"]
  worker["Worker<br/>Timescale, incidents, Telegram outbox"]
  api["API<br/>REST · SignalR · ONNX ETA"]
  clients["Live map · status page · Telegram"]

  feeds --> ingestor
  ingestor --> archive
  ingestor --> bus
  bus --> processor
  processor --> worker
  processor --> api
  worker --> api
  api --> clients
  worker --> clients
```

The system has four deployable units: Ingestor, Processor, Worker and API. Inside them the code is a modular monolith. Redis holds the hot map state. PostgreSQL with TimescaleDB and PostGIS holds schedules, stop events and warm position history. Decisions that changed the shape of the system are recorded as [architecture decision records](docs/adr/).

## Measured results

### Arrival forecasts

The published comparison is `eta-lgbm-v1` on a frozen holdout. Mean absolute error is in seconds. A forecast is paired only when the model and both baselines were available at the decision time.

| Holdout | Paired forecasts | Model | Schedule + delay | Official forecast |
|---|---:|---:|---:|---:|
| Helsinki, 2 Dec 2026, 08:15–08:35 UTC | 6,678 | 20.0 | 35.1 | 34.3 |
| Helsinki, Boston and Bergen, first experiment | 10,504 | 34.8 | 56.0 | 40.8 |

On the Helsinki holdout the model was closer overall. The official forecast and schedule plus delay were closer in several longer horizons, and the 10–20 minute band has only 14 paired forecasts. On the Boston rows of the first experiment the official forecast had the lower error: 52.6 s against 60.9 s for the model. [Horizon table](docs/stages/stage-6.md#published-helsinki-holdout-results) · [city table](docs/stages/stage-6.md).

The checked-in replay stories and the demo compose file use the later `eta-lgbm-v2` bundle. That bundle does not yet have a published holdout table, so the figures above stay on v1.

### Latency, load and stops

| Measurement | Result |
|---|---|
| Helsinki source to browser, synchronized clock, 16 Dec 2026 | p95 **1,197 ms** across 174,554 samples |
| Three-city weekday peak, 15 Dec 2026, host-clock corrected | source to browser p95 **1,616 ms** |
| Local k6, 60 map subscriptions and 20 HTTP readers | HTTP p95 **49 ms** |
| HSL stop events, weekday morning hour, 4 Nov 2026 | **92.92%** of 73,104 reference events found; absolute p95 **7.95 s** |
| HSL weekday peak, archive week 22–28 Oct 2026 | about **1,540** MQTT messages/s |
| Three-city live run, 15 Dec 2026 | **810** published positions/s |

The 15 December run kept up with the live three-city feed. A replay of a peak hour at ten times speed is recorded separately, and that throughput goal is still open. [Benchmarks](docs/benchmarks.md) · [k6 chart](docs/images/stage8-k6.png).

![Map update rate and p95 gap during the local k6 steps](docs/images/stage8-k6.png)

## Data sources

| City | Operator | Format | Delivery |
|---|---|---|---|
| Helsinki | HSL | JSON, high-frequency positioning | MQTT push |
| Bergen | Entur / Skyss | SIRI-VM XML | Incremental HTTP pull |
| Boston | MBTA | GTFS-Realtime protobuf | Full-snapshot HTTP pull |

Licences, attribution and access rules: [docs/data-sources.md](docs/data-sources.md).

Transit data: © HSL ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)) · contains data under the Norwegian licence for Open Government data ([NLOD](https://data.norge.no/nlod/en/2.0)) distributed by Entur · MassDOT/MBTA (not affiliated or endorsed) · Fintraffic / digitraffic.fi (CC BY 4.0) · weather data by Open-Meteo.com (CC BY 4.0). Data has been processed and normalized by Transit Pulse.

## Run locally

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Docker.

```shell
dotnet build TransitPulse.slnx
dotnet test --solution TransitPulse.slnx
```

The AppHost starts PostgreSQL, Redis, Redpanda and the services. The dashboard opens at https://localhost:17100.

```shell
dotnet dev-certs https --trust
dotnet user-secrets set "Parameters:postgres-password" "<value>" --project src/TransitPulse.AppHost
dotnet user-secrets set "Parameters:redis-password" "<value>" --project src/TransitPulse.AppHost
dotnet run --project src/TransitPulse.AppHost
```

PostgreSQL writes the password into its data volume on first start. Changing the secret later also needs `docker volume rm transit-pulse-postgres`, which deletes the local database.

The AppHost runs the Ingestor in `full` mode, the Processor, the Worker, the API and the Vite map. Frontend notes: [web/README.md](web/README.md). A local compose stack with archive replay is described in [docs/demo-compose.md](docs/demo-compose.md). There is no public demo URL yet. The on-demand host runbook is [docs/timeweb-demo.md](docs/timeweb-demo.md).

<details>
<summary>Ingestor modes and archive tools</summary>

`Ingestor:Mode` selects what the Ingestor does:

| Mode | What it does |
|---|---|
| `archive` (default) | Collects feeds into the raw archive. No Kafka. |
| `full` | Archive plus normalization and publishing to `positions.raw`. |
| `replay` | Reads `Replay:From` … `Replay:To` and publishes at `Replay:Speed`. |
| `dual` | Local demo only: live feeds and replay in one process. |

```shell
dotnet run --project src/TransitPulse.Ingestor -- --stats data/archive
dotnet run --project src/TransitPulse.Ingestor -- --profile data/archive 2026-10-22 2026-10-29
dotnet run --project src/TransitPulse.Ingestor -- --profile-positions data/archive 2026-10-22 2026-10-29
```

Dates are UTC days, and the second date is exclusive. Collector deploy scripts are in [deploy/collector/](deploy/collector/).

</details>

## Documentation

- [Project brief](PROJECT_BRIEF.md), in Russian: goals, architecture and the work plan.
- [Architecture decisions](docs/adr/).
- [Benchmarks](docs/benchmarks.md): measured numbers with method.
- [Stage notes](docs/stages/) and [progress](docs/progress.md).
- [Map and replay](web/README.md) · [ETA training](ml/README.md) · [API](src/TransitPulse.Api/README.md).

## License

[MIT](LICENSE)
