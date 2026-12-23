# Stage 8 — Observability, load and production

> **Status** — In progress · **Brief** — C2, C3, C7, C8 and C10

## Starting point

| Area | Available today | Stage 8 work |
|---|---|---|
| Telemetry | Ingestor, Processor, Worker and API share OpenTelemetry setup. Aspire supplies the OTLP endpoint locally. The services emit feed, processing, storage and map metrics. | Verify exported signals under load, follow a position across service boundaries and publish a health dashboard. |
| Throughput | The benchmarks record earlier Processor-only rates and live lag. The replay regression checks golden stop events on one Helsinki tram route. | Measure the current pipeline at ×10 and ×50 using a fixed archive window. Record Kafka lag and resource use alongside throughput. |
| Map latency | The browser probe measures source-to-map latency and segment ages. The earlier Helsinki window reached p95 1.22 s. The [Stage 8 off-peak window](../benchmarks.md#live-helsinki-source-to-browser) reached a raw p95 of 1.607 s. | Repeat the end-to-end measurement under load and record latency and errors for API and SignalR clients. |
| Deployment | The demo Compose stack serves a local archive replay. ADR-0016 describes on-demand public hosting. The [Timeweb runbook](../timeweb-demo.md) creates and deletes an NL-80 session. | Rehearse the deploy and teardown on a production-shaped host after approval, and verify HTTPS. |

[Shared telemetry setup](../../src/TransitPulse.ServiceDefaults/ServiceDefaultsExtensions.cs) ·
[Benchmarks](../benchmarks.md) · [Demo Compose](../demo-compose.md) ·
[Hosting decision](../adr/0016-run-the-public-demo-on-demand-with-archive-replay.md)

Start with `transitpulse.feed.records` and `transitpulse.positions.accepted`
at ingestion, `transitpulse.processor.lag` and
`transitpulse.processor.lag_time` in the Processor,
`transitpulse.worker.positions_lag_time` at storage and
`transitpulse_map_subscribers` in the API. The API exposes `/health`.
The optional [local dashboard](../demo-compose.md#local-replay-dashboard)
receives OTLP. Sampled positions carry trace context through the raw and
enriched Kafka topics.

## 8.1 Archive replay baseline

- [x] Run the Release Ingestor at ×10 and ×50 against the same Helsinki
  archive range and verify published position counts against broker offsets.
- [x] Repeat with Processor, Worker and API connected. Publish throughput,
  consumer lag and resource graphs from runs on the same recorded input.
- [x] Profile Redis, Timescale and Kafka commits in the Worker position sink
  under the same ×10 workload.
- [x] Compare batched and per-row Timescale position writes on the same input.
- [x] Profile stop-event writes with both position write strategies at ×10.
- [x] Alternate the two strategies in repeated runs and compare full pipeline times.
- [x] Test grouped stop transactions for rollback, replay and full pipeline time.
- [x] Measure scheduled replay to browser delay under load for both Worker variants.
- [x] Isolate the effect of position history writes and test one Redis update per vehicle per flush.
- [x] Compare rendered marker cadence and replay delay at ×1 with and without the Redis buffer change.
- [x] Measure sustained Worker lag for the full Helsinki peak hour at ×10.
- [x] Check three-city consumer lag during a live weekday peak.
- [x] Record the source-to-map latency in a live window and compare it with
  replay pipeline latency, using separate time origins for the two clocks.

The first check uses the full HSL feed from 2026-11-04 06:00 to 06:05 UTC and
isolates the Ingestor and Redpanda. Both runs published the same 365,163
positions. The ×10 run averaged 11,220 published positions/s over the
process lifetime. [Results and reproduction](../benchmarks.md#stage-8-ingestor-replay-baseline)
The committed [tram 9 fixture](../../tests/TransitPulse.Replay.Tests/Fixtures/hsl-tram-9-hour/README.md)
can exercise the same replay commands with the same timestamps on a smaller input.

The connected runs test ingestion through storage, with one active SignalR
viewport. [Connected pipeline results](../benchmarks.md#stage-8-connected-pipeline-replay)
Batching shortened position writes in both comparisons. The stop-event
group finished last in both batched runs. Total pipeline time increased
in one comparison and decreased in the other. PostgreSQL commits took
about half the measured stop upsert time.
[Worker timings](../benchmarks.md#worker-position-sink-profile) ·
[Batch comparison](../benchmarks.md#batched-timescale-position-writes) ·
[Stop-event profile](../benchmarks.md#stop-event-write-profile)

In the [six-run comparison](../benchmarks.md#repeated-position-and-stop-write-experiments),
mean time to zero lag was 103.32 s for the baseline, 94.26 s with position
batches and 71.19 s with both changes. The combined experiment still took
about 39 s to catch up after ingestion ended.

In four [browser runs](../benchmarks.md#browser-delay-during-paced-replay),
scheduled release to browser p95 was 67.01–68.57 s in the baseline and
32.89–37.28 s with both changes. The Redis write start to browser p95
stayed below 0.64 s.

The [Redis experiment](../benchmarks.md#position-history-and-repeated-redis-writes)
kept position history and reduced browser p95 from 31.05–37.07 s to
19.44–20.59 s at ×10. The browser received fewer intermediate updates.
At [normal replay speed](../benchmarks.md#map-cadence-at-normal-replay-speed)
the median gap between marker movements was 1.001 s in both runs. The
p95 gaps were 3.017 s and 3.016 s including stops.

The [full hour at ×10](../benchmarks.md#peak-hour-at-ten-times-speed)
reached 15,498 input records/s and 11,928 published positions/s. Worker
lag grew during replay and stop events took another 352.20 s to drain
after Ingestor exit. Keep the Worker changes experimental. C2 remains open.

The [live three-city peak](../benchmarks.md#three-city-live-peak) held
810 positions/s for an hour without sustained lag growth. The first
zero-lag poll came 3.53 s after stopping ingestion. [Late observations](../benchmarks.md#why-hsl-published-fewer-positions)
explain most of the increase in HSL timestamp rejections. The projected
1,240 positions/s remains unverified. The Ingestor now counts equal and
older timestamps separately. [Archive verification](../benchmarks.md#checking-timestamp-rejections-against-the-live-run)
reproduced the original accepted and rejected counts for all three feeds.

For C2, report the measured raw and published rates against the ×10 targets
of 15,000 records/s and 12,000 positions/s. Verify that backlog stays bounded
once downstream services are connected. For C3, the p95 below 2 seconds is
for source-to-map latency in live traffic. The archive retains its original
timestamps. Run latency to the browser on a replay clock or use processing
timestamps for replay measurements.

## 8.2 Telemetry and health dashboard

- [x] Capture telemetry from a local replay with the four deployable services.
  Graph feed rate, normalized positions, consumer lag, Worker write errors
  and map activity.
- [x] Verify a trace across the Ingestor, Kafka and downstream services.
  Exercise one failure and verify the corresponding dashboard and alert.
- [x] Provide a health view in the demo web build. Verify the public URL during deployment in 8.4.

The [Grafana dashboard](../../deploy/demo/replay.json) received metrics
from all four Release processes through the local telemetry container.
The capture used the full HSL feed on 2026-11-04 from 06:00 to 06:05 UTC
at ×5 and one Chrome viewport. The Ingestor read 470,504 records and
published 365,163 positions. It exited after 62.71 s. All four consumer
groups reached zero committed lag after 144.68 s. The dead-letter topic
was empty. All eight queries returned data. No write failures were
recorded in this baseline.

![Local Grafana replay with one map subscription](../images/stage8-replay-dashboard.png)

### Position trace and recovery

The timings and screenshot below used the original counter comparison.
The current rule reads a 30-second failure indicator from each Worker.

The [trace and alert check](../demo-compose.md#trace-a-position) repeated
the five-minute ×5 run with one sample per 1,000 positions and two
temporary write failures in an isolated database. One Tempo trace
contained the following spans. The two writes share the buffer span as
their parent. Offsets are relative to the start of enqueue.

| Span | Start (ms) | Duration (ms) |
|---|---:|---:|
| Ingestor enqueue | 0 | 0.023 |
| Processor process | 399.26 | 0.070 |
| Worker buffer | 98,350.94 | 0.014 |
| Redis flush, 5,022 positions | 98,379.74 | 320.52 |
| Timescale flush, 493 positions | 98,700.30 | 743.86 |

The Processor finished this message about 98 s before the Worker picked it
up. The position sink paused consumption while retrying failed batches.
Grafana reported firing at 10.54 s and 99.47 s after Ingestor launch and
recovery at 70.26 s and 140.29 s. All four groups reached zero committed
lag by 169.82 s. The dead-letter topic remained empty.

![Two write failures and recoveries on panel 4](../images/stage8-write-alert.png)

The affected batches had no sampled failure spans in the ×5 capture.
A separate replay of the first second at ×1 sampled all 1,233 positions.
One trace contained one Redis flush, 48 failed Timescale attempts and a
successful retry. All writes had the same buffer parent. The replay reused
the database, so a successful retry may encounter an existing row.

### Public service status

The [status page](../demo-compose.md#public-service-status) ran without
Grafana during an HSL replay at ×2 using the Release API and the production
web build. With one subscribed map, a 60-second sample contained 17,636
vehicle changes and zero failed map ticks. Headless Chrome checked widths
of 320, 375 and 1,080 pixels. Blocking both requests hid the previous
values and restoring access resumed updates without a reload.

![Map API health and one minute of activity](../images/stage8-status.png)

## 8.3 API and SignalR load

- [x] Run k6 scenarios for map viewport subscriptions and representative API
  reads. Record concurrency, throughput, latency distributions and errors.
- [x] Use BenchmarkDotNet on a hot path identified by the end-to-end run.
  Repeat the system measurement after any optimization.

The [k6 run](../benchmarks.md#map-and-api-load) exercised up to 60
subscriptions and 20 independent readers. No checks failed. At that step
HTTP p95 was 49 ms and the p95 gap between nonempty map updates was
1,187 ms. The [microbenchmarks](../benchmarks.md#map-viewport-cost) isolated
Redis reads and delta calculation. After correcting the viewport dimensions,
[paired runs](../benchmarks.md#sharing-identical-viewport-reads) found shorter
map update gaps at p50 and p95 for identical subscriptions, with higher HTTP
p95 in both pairs. The [mixed viewport run](../benchmarks.md#mixed-map-viewports)
kept 60 connections and 20 readers fixed. The median update gap was
110-114 ms with six boxes and 419-443 ms with 60 distinct boxes.
The [stop event profile](../benchmarks.md#stop-event-request-profile)
identified repeated copies of the stop catalogue. Reusing an immutable
snapshot reduced event GET p95 to about 26 ms in both fixed-window runs.
The [live HSL window](../benchmarks.md#live-helsinki-source-to-browser)
recorded 1,607 ms source-to-browser p95 with the host about 450 ms fast.
A [synchronized remasure](../benchmarks.md#live-helsinki-with-a-synchronized-host-clock)
reached 1,127 ms raw p95 (NTP within about ±12 ms). During the
[three-city peak](../benchmarks.md#peak-browser-latency), raw Helsinki p95
was 2,376 ms with the host about 751–768 ms fast; after linear offset
correction p95 is **1,616 ms**. A
[synced evening three-city remasure](../benchmarks.md#synced-clock-three-city-evening-hour)
reached **1,197 ms** raw p95 (NTP within about ±30 ms).

## 8.4 Deployment

- [ ] Measure memory and CPU with the demo Compose stack on a production-shaped
  host within the brief's budget.
- [ ] Verify HTTPS and automated deploy and teardown through the demo runbook.
- [x] Install the [replay chart](../../deploy/helm/README.md) on local kind and verify
  the archived arrival at stop `1171413` through Caddy. Processor waits until the
  API recognizes the stop so the first schedule read follows GTFS import.
- [x] Confirm the [Helm job](../../.github/workflows/ci.yml) on a hosted CI runner.
  The [kind replay](https://github.com/starmucks/transit-pulse/actions/runs/49375059616/job/151957988736) passed on Ubuntu 24.04.

## Stage acceptance

- [x] Publish throughput, lag and latency results with inputs and [reproduction steps](../benchmarks.md#repeating-the-three-city-run).
- [x] Show the health dashboard and the distributed trace locally.
- [x] Verify the Helm CI run.
- [ ] Verify the production-shaped Compose deployment.
