# Demo compose runbook (stage 3.9 scaffold)

Local, production-shaped stack for ADR-0016: **docker compose** with Ingestor
**dual** mode (starts in **replay**) of a three-city golden hour — **2026-11-04
14:00–15:00 UTC** (Helsinki afternoon / Bergen afternoon / Boston morning): HSL
tram route `1009` sliced in the **archive** only, plus full Entur and MBTA hour
files. **GTFS** snapshots are full (entire HSL network + Entur + MBTA) so **Live**
catalogue, stops and route panels match online feeds. Processor uses **today's**
service date by default (live-first); pin `SCHEDULE_SERVICE_DATE=2026-11-04` only
when you need golden-hour trip matching during Replay. Caddy serves `web/dist`.
No VPS collector involved. The public Timeweb session is documented in
[timeweb-demo.md](timeweb-demo.md).

The committed Replay.Tests fixture `hsl-tram-9-hour` (06Z) is unchanged; demo
data under `deploy/demo/data/` is gitignored and rebuilt by `prepare-golden.ps1`
from `D:\TransitPulse` (override with `TRANSITPULSE_ARCHIVE` / `TRANSITPULSE_GTFS`).

## Prerequisites

- Docker with Compose v2
- .NET SDK (for `prepare-golden.ps1` / SliceReplayFixture, and if you rebuild images from a dirty tree)
- Node.js for the static web build
- Local collector mirror at `D:\TransitPulse` (archive + GTFS) unless env overrides are set

## Prepare once (or after fixture changes)

From the repository root:

```powershell
Copy-Item deploy/demo/.env.example deploy/demo/.env
./deploy/demo/prepare-golden.ps1

cd web
npm ci
npm run build
cd ..
Remove-Item -Recurse -Force deploy/demo/web-dist -ErrorAction SilentlyContinue
Copy-Item -Recurse web/dist deploy/demo/web-dist
```

## Start → health → warm → URL

```powershell
docker compose -f deploy/demo/docker-compose.yml --env-file deploy/demo/.env up --build -d
```

1. **Health:** `curl http://localhost:18080/health` → healthy API through Caddy
   (host port **18080** avoids clashing with other local stacks on `:8080`).
2. **Warm-up:** wait until Worker has imported the three GTFS zips (`hsl`,
   `entur-sky`, `mbta`) and Ingestor has been replaying for ~30–60 s
   (`docker compose … logs -f ingestor worker`).
3. **URL:** open [http://localhost:18080](http://localhost:18080) — map over
   SignalR. City switcher covers Helsinki, Bergen and Boston; **Live | Replay**
   toggles the Ingestor source when `Demo__SourceSwitchEnabled` is set. Live
   uses today's schedule; Replay moves the golden-hour archive (set
   `SCHEDULE_SERVICE_DATE` + compose `Schedule__ServiceDate` only if you need
   trip match on `2026-11-04`). The API loads the verified `eta-lgbm-v2` bundle
   from `artifacts/eta-city-experiment/onnx-v2-entur60`. Vehicle and stop cards
   then show the next-stop model forecast in all three cities.
4. Optional latency bench: [http://localhost:18080/?bench=1](http://localhost:18080/?bench=1).

## Public service status

Select **Status** on the map or open [the status page](http://localhost:18080/status).
Keep the map open in another tab to generate updates. The standard demo
serves this page without the optional telemetry container. The status tab
does not create its own SignalR subscription.

The API badge reflects `/health`, including database and cache checks.
It cannot verify source freshness, Kafka backlog or the Worker. A healthy
API can serve a quiet map when replay ends. The chart counts changes
sent to subscribed views, so moving a viewport or opening another map
can change the rate. Update errors count failures in map ticks.

The page polls every five seconds while visible. If a request fails,
its figures disappear until the next successful check. Do not expose
Grafana or the OTLP receiver through the public proxy.

## Local replay dashboard

After preparing the fixture and web build, use this command instead of the
standard start command to include the optional telemetry container.

```powershell
$demo = @('-f', 'deploy/demo/docker-compose.yml', '-f', 'deploy/demo/telemetry.yml', '--env-file', 'deploy/demo/.env')
docker compose @demo up --build -d
```

Open [the map](http://localhost:18080) and keep it visible while viewing
[Transit Pulse replay](http://127.0.0.1:13000/d/transitpulse-replay/transit-pulse-replay)
in a second window. The four services wait for the local receiver and export
metrics every five seconds. Rates need at least two samples. The dashboard
shows the last five minutes by default. Select the replay interval to
inspect a completed run.

- Feed counters measure receipt and acceptance before Kafka delivery.
- Processor lag counts unread positions across assigned partitions.
  The [benchmark](benchmarks.md#sampling-and-reproduction) tracks committed
  offsets, which also include work awaiting a commit.
- History writes count thinned positions. Failure counters accumulate since
  Worker startup. Missing error series count as zero only when the history
  counter has a sample in the last 15 seconds.
- Map panels need a subscribed client. Vehicle counts include removals
  and can count the same vehicle across multiple subscriptions.

Grafana allows anonymous viewing on loopback. Keep this development stack
off public hosts. OTLP stays inside the Compose network. Removing the
telemetry container discards the captured data. Stop with both files.

```powershell
docker compose @demo down
```

### Trace a position

Open Grafana Explore, select Tempo and run this TraceQL query over the
replay interval. Allow time for the Worker to drain and export its spans.

```traceql
{ name = "timescale flush" }
```

The telemetry override sets `Kafka__TraceEvery=1000` on Ingestor. This
samples the first position and every thousandth thereafter. The default
is zero. Use 1 only for a short diagnostic slice. Each sampled position
carries a W3C `traceparent` Kafka header. The payload and key stay unchanged.

1. `position enqueue` measures serialization and submission to the local
   Kafka producer. Broker acknowledgement happens asynchronously.
2. `position process` records the raw topic, partition, offset and verdict.
   Only accepted positions continue to the enriched topic.
3. `position buffer` records the enriched topic, partition and offset.
   Thinning can omit either write. The gap before this span includes
   waiting in Kafka and any Worker backlog.
4. `redis flush` and `timescale flush` measure the entire shared batch for
   each sampled member. Avoid summing these spans across positions.
   A failed batch retains its sampled parents until the next attempt.
   Search for `{ name = "timescale flush" && status = error }` to find retries.

### Inspect a write failure

The [local rule](../deploy/demo/alerts.yml) checks every ten seconds.
Each Worker reports 1 for 30 seconds after its most recent Redis or
TimescaleDB position write failure, using a monotonic clock. Grafana
uses the latest sample per series within 15 seconds. Missing samples
count as zero. A restart or a long telemetry gap can hide a failure.
Resuming exports after the window expires leaves the rule clear even
when cumulative error counters remain positive.

In an isolated, disposable replay database only, add the following
constraint before starting ingestion. Wait for the red annotation on
panel 4 and then remove the constraint. Existing rows are left in place.

```sql
ALTER TABLE public.vehicle_positions ADD CONSTRAINT trace_test_block CHECK (false) NOT VALID;
-- After observing the failure
ALTER TABLE public.vehicle_positions DROP CONSTRAINT trace_test_block;
```

Confirm that writes resume, the counter flattens and the panel shows a
green recovery annotation. The demo configures no external contact point.

## Stop (billing → 0 on a paid host)

```powershell
docker compose -f deploy/demo/docker-compose.yml --env-file deploy/demo/.env down
# Tear down volumes too when the session must leave no state:
docker compose -f deploy/demo/docker-compose.yml --env-file deploy/demo/.env down -v
```

On Timeweb, deleting the VM stops the server charge. Powering the VM off does not.
See [timeweb-demo.md](timeweb-demo.md).

## Memory budget

Hard limits in compose sum to about **6.75 GB** (Redpanda 2.5 G, Timescale 1 G,
Processor 1 G, Ingestor 1 G, and the other services). A local replay sample used
about 3.6 GB of container memory. Keep the host at **≥ 6 GB RAM** and do not
co-locate with the phase-A collector (ADR-0016). The public host uses NL-80 (8 GB).

## Not in this scaffold

- Image registry publish / CI deploy
- Deploy onto the archive collector VPS
