<p align="right"><strong>English</strong> · <a href="README.ru.md">Русский</a></p>

# Transit Pulse

Three live public-transport feeds, three protocols, one pipeline. Helsinki pushes MQTT JSON, Bergen sends incremental SIRI-VM XML, and Boston returns GTFS-Realtime protobuf. Every response is archived as received, replayed through the same services, and checked against recorded arrivals, operator stop events and the official forecast.

[![CI](https://github.com/starmucks/transit-pulse/actions/workflows/ci.yml/badge.svg)](https://github.com/starmucks/transit-pulse/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)

## Measured results

These figures come from the archive, the live pipeline and the same `eta-lgbm-v2` bundle that the map and the replay serve. Method, machine and date sit next to each number in [docs/benchmarks.md](docs/benchmarks.md).

| Measurement | Result |
|---|---|
| Arrival forecast, three-city holdout, 22,208 paired forecasts | model **38.6 s**, schedule + delay **73.5 s**, official forecast **43.3 s** |
| Same forecasts within 60 s of the observed arrival | model **83.9%**, official forecast **79.4%** |
| Helsinki holdout, 6,678 paired forecasts | model **20.2 s**, official forecast **34.3 s**; within 60 s **94.2%** against **85.9%** |
| Boston holdout, 14,544 paired forecasts | model **46.4 s**, official forecast **46.7 s** |
| Bergen holdout, 986 paired forecasts | model **48.5 s**, official forecast **54.3 s** |
| Forecasts 0–2 minutes before arrival, 18,952 paired | model **22.5 s**, official forecast **33.6 s**; within 60 s **94.0%** |
| Helsinki source to browser, three-city evening run, synchronized clock, 16 Dec 2026 | p95 **1,197 ms** across 174,554 samples |
| Helsinki source to browser, three-city weekday peak, 15 Dec 2026, host-clock corrected | p95 **1,616 ms** |
| Helsinki source to browser, synchronized clock, off peak | p95 **1,127 ms** across 18,300 samples |
| Stop events against the HSL reference, 4 Nov 2026 morning hour | **92.92%** of 73,104 events found; absolute p95 **7.95 s** |
| Stopped and passed calls in that hour | **98.02%** of 43,437 HSL calls paired |
| Calculated arrival delay against HSL `dl` | **98.33%** of 28,473 arrivals compared; **98.16%** within 30 s |
| Three-city live run, 15 Dec 2026 | **810** published positions/s; consumer groups drained in **3.53 s** |
| Stop events written in that hour | **103,416** distinct ids matched PostgreSQL exactly |
| Live hour resource use | four processes averaged **1.13** cores and **694 MiB** |
| HSL weekday peak, archive week 22–28 Oct 2026 | about **1,540** MQTT messages/s; about **81 million** messages on a weekday |
| Raw archive volume | about **3.3 GiB** a weekday after Parquet and zstd |
| Local k6, 60 map subscriptions and 20 HTTP readers | HTTP p95 **49 ms** |
| Stop-event GET after the immutable catalogue cache | p95 **26 ms** |
| ONNX bundle against LightGBM | **28,677** fixtures; .NET maximum error **1.14 × 10⁻¹² s** |

### Arrival forecast by city

`eta-lgbm-v2` was scored on 24 Dec 2026 from the saved model. Mean absolute error is in seconds. A forecast is paired only when the model and both baselines were available at the decision time.

| Holdout | Paired forecasts | Model | Schedule + delay | Official forecast | Model within 60 s |
|---|---:|---:|---:|---:|---:|
| Helsinki, Boston and Bergen | 22,208 | 38.6 | 73.5 | 43.3 | 83.9% |
| Helsinki, 2 Dec 2026, 08:15–08:35 UTC | 6,678 | 20.2 | 35.1 | 34.3 | 94.2% |
| Boston, 1, 2 and 4 Dec 2026 | 14,544 | 46.4 | 92.7 | 46.7 | 79.4% |
| Bergen, 1 and 2 Dec 2026 | 986 | 48.5 | 50.6 | 54.3 | 80.3% |
| All cities, 0–2 min before arrival | 18,952 | 22.5 | 56.6 | 33.6 | 94.0% |
| Helsinki, 0–2 min before arrival | 6,201 | 16.2 | 31.5 | 31.4 | 97.8% |
| Boston, 0–2 min before arrival | 12,003 | 25.9 | 71.5 | 35.1 | 91.8% |
| Bergen, 0–2 min before arrival | 748 | 20.0 | 26.9 | 27.4 | 97.1% |

On the longer horizons the official forecast is often closer. In Helsinki, schedule plus delay had the lower error in the 2–5 and 5–10 minute bands. In Boston, the official forecast had the lower error from 2 to 10 minutes. The 10–20 minute Helsinki band has 14 paired forecasts. [Horizon tables](docs/benchmarks.md#eta-holdout-for-eta-lgbm-v2).

## What the engineering does

**Three protocols become one vehicle model.** Helsinki pushes high-frequency MQTT JSON. Bergen answers an incremental SIRI-VM XML poll. Boston returns a full GTFS-Realtime protobuf snapshot. Adapters normalize identity, delay, occupancy and time into one `VehiclePosition`. A new city is a new adapter. The Processor, the API and the map keep that same model. [ADR-0006](docs/adr/0006-normalize-every-feed-into-one-vehicle-position-model.md)

**The raw feed is the source of truth.** The Ingestor is a .NET 10 Native AOT service. It stores every response as received, in hourly Parquet files with zstd, before normalization. A later fix can be replayed from that archive through the same pipeline. [ADR-0003](docs/adr/0003-run-the-collector-as-native-aot-with-a-raw-parquet-archive.md)

**Stream processing keeps trip state.** The Processor matches each position to a scheduled trip and route shape, detects arrivals, departures and passes, enriches delay, and flags bunching. State and the next Kafka offsets are written together to Redis before those offsets are committed, so a restart resumes from the same history. Stop events stored in Postgres use deterministic ids, so a repeated event updates the same row. [ADR-0014](docs/adr/0014-checkpoint-processor-state-before-committing-offsets.md)

**The live map reads a hot path.** Redis holds the current vehicle positions. The API reads the subscribed viewport, and SignalR sends only the vehicles that changed in that area. Timescale keeps thinned history for later queries. [ADR-0017](docs/adr/0017-stream-map-vehicles-as-viewport-deltas.md) · [ADR-0018](docs/adr/0018-separate-hot-redis-cadence-from-warm-timescale-thinning.md)

**The arrival model is trained offline and served as ONNX.** The API returns a versioned `eta-lgbm-v2` forecast next to schedule plus current delay. The published comparison uses the same decision time for the model, that baseline and the official forecast. [ADR-0020](docs/adr/0020-train-eta-offline-and-serve-onnx-in-the-api.md) · [ml/README.md](ml/README.md)

**An incident is a corridor.** The Worker looks for several routes that are unusually late together. Helsinki can be confirmed by a nearby traffic announcement. Telegram delivery goes through a PostgreSQL outbox, so a redelivered alert does not send a second message. [ADR-0019](docs/adr/0019-detect-corridor-incidents-in-the-worker.md)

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

Four deployable units run as a modular monolith: Ingestor, Processor, Worker and API. Redis holds the hot map state. PostgreSQL with TimescaleDB and PostGIS holds schedules, stop events and warm position history. [ADR-0009](docs/adr/0009-build-a-modular-monolith-with-four-deployable-units.md). The other decisions are in [docs/adr](docs/adr/).

## What the running system shows

![Live Helsinki map with delay colours, city totals and the incident count](docs/images/readme-helsinki-en.png)

![Selected bus with the next stop and the model forecast beside schedule plus delay](docs/images/readme-vehicle-en.png)

![Archive replay of Helsinki route 70, with the journal comparing the model and both baselines](docs/images/readme-replay-en.png)

![Corridor incident on routes 105 and U, with mean delay and confirmation status](docs/images/readme-incident-en.png)

The live map covers Helsinki, Bergen and Boston. A vehicle card shows the next stop and the current model forecast. The archive replay plays one trip and records where the model was closer than schedule plus delay and the official forecast. [Map and replay notes](web/README.md)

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

The AppHost runs the Ingestor in `full` mode, the Processor, the Worker, the API and the Vite map. A local compose stack with the live map is described in [docs/demo-compose.md](docs/demo-compose.md).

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
