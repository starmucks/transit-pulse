# Progress

Short notes per stage or week: what was done, what was learned about the system, problems.

## Stage 0 — Foundation (2026-10-09 … 2026-10-15)

**Done**
- Repository skeleton: .NET 10 SDK pinned, Central Package Management, analyzers with warnings as errors, `.slnx`; domain model `VehiclePosition` with invariants and 19 tests.
- GitHub process: CI (build, test, format) on every PR, ruleset on `main` (PR only, required check, squash only), issue and PR templates, milestones per stage.
- Claude Code tooling: hooks (build/test after edits, format before commit), skills, reviewer and test-writer subagents.
- Data source terms: licences, attribution and mandatory request rules for HSL, Entur, MBTA, Digitraffic and Open-Meteo ([data-sources.md](data-sources.md)).
- Local infrastructure on .NET Aspire: PostgreSQL with TimescaleDB and PostGIS, Redis, Redpanda and Redpanda Console, with memory limits mirroring the production budget.
- ADRs: [0001](adr/0001-record-architecture-decisions.md) (record decisions), [0002](adr/0002-use-redpanda-instead-of-apache-kafka.md) (Redpanda instead of Apache Kafka).

**Learned**
- Persistent containers keep state that must match the AppHost configuration: auto-generated passwords changed on every run and broke the Postgres volume on the second start. Fix: explicit secret parameters and fixed ports; the check is now "two runs in a row", not one.
- `timescale/timescaledb-ha` stores data outside the default Postgres path, and init scripts run before application databases exist — extensions go into `template1`.
- MBTA terms are a revocable licence agreement rather than CC BY; the raw archive and replay (brief §13) cover that risk.
- Idle memory, measured locally: Postgres 88 MiB, Redis 10 MiB, Redpanda 277 MiB, Redpanda Console 45 MiB.

**Problems**
- The Aspire dashboard showed no resources until the ASP.NET Core development certificate was trusted (`dotnet dev-certs https --trust`).
- The collector server has only 10 GB of disk: raw data stays on it for about a day, so the daily transfer and a disk alert are required from day one of stage 1.

## Stage 1 — Data collection (2026-10-15 … 2026-11-02)

**Done**
- Ingestor (.NET 10, Native AOT) collecting ten feeds of three cities 24/7 on a 2 vCPU / 2 GB server since 2026-10-21: HSL positions over MQTT, Entur SIRI-VM/ET/SX, MBTA and HSL GTFS-RT, Open-Meteo weather, plus twice-daily GTFS schedule snapshots. Raw responses are kept as received in hourly Parquet + zstd files, copied to a local PC over SSH with SHA-256 checks ([ADR-0003](adr/0003-run-the-collector-as-native-aot-with-a-raw-parquet-archive.md)).
- Three adapters normalize JSON/MQTT push, incremental SIRI XML pull and GTFS-RT protobuf pull into one `VehiclePosition` and publish it to `positions.raw` ([ADR-0006](adr/0006-normalize-every-feed-into-one-vehicle-position-model.md)); contract tests on saved real responses.
- Own MQTT 3.1.1 client ([ADR-0004](adr/0004-use-a-minimal-mqtt-client-for-the-hsl-feed.md)), positions dropped under backpressure and rebuilt from the archive ([ADR-0005](adr/0005-drop-positions-under-backpressure-and-rebuild-them-from-the-raw-archive.md)), own restart backoff ([ADR-0007](adr/0007-retry-feed-sources-with-own-backoff-instead-of-polly.md)), per-feed metrics and a "feed is silent" health check.
- Replay mode (×1…×50 or as fast as possible) and archive tools (`--stats`, `--profile`, `--profile-positions`, `--repair`); the daily flow profile is in [benchmarks.md](benchmarks.md).

**Learned**
- The weekday peak is twice the evening sample used in the brief: HSL ~1,540 messages/s at 08:00 and 16:00. 22–32 % of HSL messages are byte-for-byte copies (trams send each message four times), so ~1,180 positions/s remain; Bergen and Boston add ~32 and ~43.
- Sources differ in more than format. MBTA TripUpdates carry no `delay` at all, so Boston's delay must come from the schedule. A fresh SIRI `requestorId` returns the whole day's journeys in several pages, and only VM marks the pages with `MoreData`. HSL trip start times run past 24:00 and shifted by an hour on the night clocks went back.
- A Parquet file is unreadable without its footer, so hourly files are written as `.tmp` and renamed on close; flushing row groups by time would not make an open file readable.
- One vCPU was not enough on a weekday (`cpu.pressure` full 41–61 %); the collector moved to 2 vCPU after measuring.
- `PublishAot` turns off EventSource, so `dotnet-counters` cannot see the process unless `EventSourceSupport=true` is set; `Confluent.Kafka` needs `TrimmerRootAssembly` under AOT.

**Problems**
- 102 out-of-memory restarts over 40 h (2026-10-19/20) went unnoticed until the health script learned to count restarts and memory.
- No collection on 2026-10-21 10:24–19:15 UTC (server move); no schedule snapshots before 20–21.10.
- A local `full` run shared the server's `ET-Client-Name` and both hit Entur's rate limit; local runs now use their own client name.
- The stage took 2.5 weeks instead of 1.5.

## Stage 2 — Stream processing (2026-11-02 … 2026-11-22)

**Done**
- GTFS static pipeline: streaming reader and snapshot sanity check, versioned import into Postgres via binary `COPY` and partition attach, Worker on a daily schedule ([ADR-0008](adr/0008-store-gtfs-snapshots-as-partitions-with-plain-sql-migrations.md)).
- Processor skeleton: consumer group on `positions.raw`, plausibility filter, topics for enriched positions, stop events, anomalies and DLQ; one process-wide loop keyed by vehicle ([ADR-0009](adr/0009-build-a-modular-monolith-with-four-deployable-units.md), [ADR-0010](adr/0010-key-positions-by-vehicle-and-process-them-in-one-loop.md)).
- Trip lookup (≥ 95 % of HSL positions with a trip id), map matching with a forward-only re-anchor window ([ADR-0011](adr/0011-match-positions-to-the-route-in-a-window-and-re-anchor-only-forward.md)), stop arrival/departure/passed detection compared to HSL `hsl-stop` ground truth, schedule delay enrichment, bunching episodes ([ADR-0013](adr/0013-detect-bunching-in-one-process-from-scheduled-headways.md)).
- Recovery: Redis state checkpoint before offset commit, fail-closed without a checkpoint, DLQ after N failures, idempotent `StopEventSink` into Postgres ([ADR-0014](adr/0014-checkpoint-processor-state-before-committing-offsets.md)); kill/restart integration tests green.
- Replay regression on an HSL tram-9 hour slice in CI; live Processor lag ≥ 1 h recorded; stage-1 leftovers (#36/#50) and a 20-event map spot-check for acceptance.

**Learned**
- HSL stop events are a usable automatic ground truth (weekday peak hour: calls found ≥ 97 %, class match ≥ 95 %, absolute p95 time ≤ 10 s), but trains stay a known weak spot — platforms sit tens of metres off the GTFS shape.
- One Processor thread clears the C2 budget locally (~100k msg/s with trip lookup and matching vs a 12k target); bunching still forces a singleton until route-keyed repartitioning.
- At-least-once plus deterministic event ids and upsert sinks is enough for “no loss, no duplicates after restart” without Kafka transactions.
- Collection can look healthy while throughput collapses; `health.sh` now fails on broker reconnect storms and on hours that fall below 70 % of the same weekday hour a week ago.

**Problems**
- Host network packet loss still affects the collector (worked around, not fixed).
- Live lag acceptance used a Saturday evening window. The later three-city weekday peak is in the stage 8 notes.
- Local Processor fail-closes if Redpanda has committed offsets but Redis has no matching checkpoint (reset the volume or the group).

## Stage 3 — Storage, API, map (2026-11-22 … 2026-11-27)

**Done**
- Timescale warm hypertables + Redis GEO position sink ([ADR-0015](adr/0015-store-thinned-positions-in-redis-geo-and-timescale.md)); API catalogue, stop events, punctuality REST; SignalR viewport deltas ([ADR-0017](adr/0017-stream-map-vehicles-as-viewport-deltas.md)); React MapLibre map with stop/route UI; local latency bench and README screenshot.
- [ADR-0018](adr/0018-separate-hot-redis-cadence-from-warm-timescale-thinning.md) Accepted: hot Redis 250 ms vs warm 10 s; remasured source→map **p50 3.00 s / p95 3.73 s**. Later synchronized windows met C3. Ingest receive stamp splits source age vs pipeline in `?bench=1`.
- Local demo compose scaffold under `deploy/demo/` ([docs/demo-compose.md](demo-compose.md)).
- Merged PRs: #94–#100 (API/map/latency path); C3 stamp + demo scaffold on close branch.

**Learned**
- After hot Redis/tick cuts, almost all remaining C3 lag sits **before Redis** (source age + ingest + Kafka + Processor + Worker). Further tick shrinkage has little budget left; push-on-write SignalR stays deferred.
- Phase-A collector host (~1–2 GB) cannot host the ~4 GB demo stack; ADR-0016’s separate pay-per-use session is the right shape.

**Problems**
- C3 p95 &lt; 2 s not met (~3.7 s); honest HSL source-age floor already ~1.2 s p95.
- Collector hoster network flaps continue (22.11, 25.11); phase A ends after the paid period without a replacement always-on VPS.
- The on-demand demo session is documented in [timeweb-demo.md](timeweb-demo.md).

**Decisions (2026-11-25)**
- [ADR-0016](adr/0016-run-the-public-demo-on-demand-with-archive-replay.md): end always-on archive VPS after the paid period; public demo is a pay-per-use compose session with **archive replay by default** (live feeds optional); full Parquet history and ML stay on the PC; C8 does not require 24/7 uptime.
- Collector incident 25.11 ~06Z onward (same hoster network class as 22.11) excluded from C5; pull brought the PC archive up through 25.11 18Z.

## Stage 4 — All three cities (2026-11-27 … 2026-11-30)

**Done**
- Bergen and Boston GTFS through the same Worker importer (#111); Processor multi-feed schedules and live enriched / stop events (#113); city switcher on the map (#114); feed punctuality + three-city comparison (#116).
- Timetable contract for Bergen/Boston stop events in [benchmarks.md](benchmarks.md) (stage 4.2). Draft release notes [releases/v0.4.md](releases/v0.4.md).

**Learned**
- Outside HSL, trip identity is the GTFS `trip_id`; descriptor parsing must not swallow those ids. MBTA delay still appears only after an observed arrival against the schedule.
- Polled feeds (Entur 30 s, MBTA 15 s) look “slow” on the map next to HSL MQTT — product expectation, not a map bug.
- City-day on-time % is meaningless while `StopEventSink` leaves `delay_sec` null; show `—` instead of a fake 0%.

**Problems**
- Continuous aggregate for the current UTC day can lag until an explicit refresh in local Aspire.
- Covering boxes for route-only Subscribe are feed-specific constants; still no route-keyed repartitioning (ADR-0013).

## Stage 5 — Incidents and alerts (2026-11-30 … 2026-12-05)

- Added durable anomaly and incident storage, the corridor detector, and Helsinki confirmation using Digitraffic.
- Added Telegram subscriptions and delivery backed by a PostgreSQL outbox. `AlertDispatchC4Tests` verifies that redelivery produces a single notification.
- Added the map layer and operator panel. A replay of archived Helsinki observations produced an unconfirmed incident affecting routes `1025` and `1030`, and the Chrome check opened it from its marker. See the [stage checklist](stages/stage-5.md) for the window and the schedule fallback used in the replay.
- The archived replay exposed overlap between the detector window and its historical baseline. The fix in [PR #135](https://github.com/starmucks/transit-pulse/pull/135) gives the baseline an exclusive cutoff before the current window.
- Acceptance passed. [Release v0.5](https://github.com/starmucks/transit-pulse/releases/tag/v0.5) · [Release notes](releases/v0.5.md)

## Stage 7 — Arrival predictions on the map (2026-12-09)

- Added versioned Helsinki next-stop forecasts to vehicle cards and matched
  stop timetable calls. A stop call falls back to its schedule when the
  matching estimate expires and the call is still upcoming.
- Added a map replay for route 71 at Paavalinkirkko. It shows the three
  forecasts at the decision time and reveals their errors at the recorded
  arrival. The comparison links to the separate holdout results.
- Replaced fixed integration-test dates with recent timestamps after aged
  examples fell outside TimescaleDB's retention window.
  [Acceptance](stages/stage-7.md#stage-acceptance) · [Release notes](releases/v0.7.md)

## Stage 8 — Observability, load and production (closed 2026-12-24)

- Published throughput, lag and latency measurements, including the three-city live peak and the synchronized browser windows.
- Local Grafana dashboard, distributed trace and public status page.
- Helm replay chart verified on local kind and in CI. Demo Compose and the on-demand Timeweb session runbook are documented.
- 2026-12-25: public demo switched to the live map; GTFS is refreshed on start ([ADR-0022](adr/0022-run-the-public-demo-live-and-refresh-gtfs-on-start.md)).
- Arrival model `eta-lgbm-v2` holdout recorded in [benchmarks.md](benchmarks.md#eta-holdout-for-eta-lgbm-v2).
- [Stage notes](stages/stage-8.md) · [README](../README.md)
