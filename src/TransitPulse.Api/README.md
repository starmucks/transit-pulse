# TransitPulse.Api development notes

- **Fourth deployable unit** (ADR-0009) — REST catalogue, observed stop and punctuality reads, SignalR map deltas,
  and internal gRPC arrival prediction.
- **Map ticks.** Subscriptions with the same feed, exact bounding box and route filter share a successful
  Redis read for one tick. Each connection keeps its own last frame and subscription generation.
- **Map activity.** `GET /api/v1/map/activity` returns the current subscription count, changes
  per completed second (oldest first, at most 60) and the number of failed map ticks in that
  window. Each API process keeps its own in-memory window, reset on restart. Counts include
  additions, updates and removals sent to each viewport. No vehicle or connection IDs are returned.
- **Read-only GTFS.** `GtfsCatalogueReader` locks `gtfs.routes` / `stops` / `trips` / `shapes` / `stop_times` in ACCESS SHARE, then
  chooses the active snapshot, then reads (same rule as `TripScheduleReader`, ADR-0008). Never cache a `snapshot_id`
  across requests without putting it in the cache key.
- **HybridCache.** L1 in-process + L2 Redis (`AddRedisDistributedCache`). Keys are `gtfs:{feedId}:{snapshotId}:…`.
  The factory reads that fixed snapshot id (not “active” again). Missing active snapshot is **not** looked up in the
  cache. If the pinned snapshot is dropped mid-read, the factory fails (not stored) and the API returns 404 — never an
  empty catalogue under that key.
- **Stop catalogue.** The sealed `StopCatalogue` holds an immutable array of immutable stop records.
  This lets HybridCache reuse one local snapshot across requests. Keep the whole object graph immutable.
  The `stops:v2` suffix separates the Redis object from the old array during rolling upgrades.
  Each request still resolves the active snapshot before the cache lookup.
- **Observed stop events (3.4).** `GET …/stops/{stopId}/events` returns recent rows from `stop_events`
  (default last 60 minutes via `TimeProvider`, optional `since` / `limit`). Unknown stop or missing GTFS snapshot →
  404; known stop with nothing in the window → 200 `[]`.
- **Stop board (7.3).** `GET …/stops/{stopId}/arrivals` returns up to 12 items in the next hour, plus
  `asOf`. It reads the active GTFS calendar and times for all supported feeds. A fresh
  exact next-stop model prediction can replace the matching trip, service date and stop sequence
  in Helsinki, Bergen and Boston. Model candidates must be within 2 km of the stop. Each item
  includes its source, source timestamp and model expiry when applicable. A replacement model
  row carries the matching timetable fallback. Each row also carries `vehicleId` when a nearby
  live vehicle is still serving that trip and has not passed the stop; otherwise `vehicleId` is null.
  A live read or inference failure preserves available timetable rows and sets `liveUnavailable`.
  A known stop can return an empty board.
- **Route live vehicles.** `GET …/routes/{routeId}/vehicles` counts hot-map vehicles on that route inside the city
  covering box (same GEO path as map ticks). Unknown route → 404. Ferry and rail routes stay in the catalogue, but
  their vehicles are omitted from this count and from SignalR map frames.
- **One live vehicle.** `GET …/feeds/{feedId}/vehicle?vehicleId=` returns the current hot-map position of one
  vehicle, including ids that contain `/`. Missing hash, unknown feed, or a ferry/rail vehicle → 404.
- **City snapshot.** `GET …/feeds/{feedId}/snapshot` counts live vehicles in the city covering box after dropping
  ferry and rail, split into bus / tram / metro, plus boarding stops (`location_type` 0) and remaining catalogue
  routes. No active GTFS snapshot → 404. The GEO read uses a higher cap than one map frame so city totals are not
  truncated at 500.
- **Route punctuality.** `GET …/routes/{routeId}/punctuality` reads `punctuality_by_route_day` for one UTC `day`
  (default today). Unknown route → 404; known route with no aggregate row → 200 with zero counts.
- **Feed punctuality (4.4).** `GET …/feeds/{feedId}/punctuality` sums the same CAGG for the feed/day
  (arrival-weighted mean delay). No active GTFS snapshot → 404; empty day → 200 zeros.
- **Active incidents (5.6).** `GET …/feeds/{feedId}/incidents` lists the latest entry per route group,
  newest update first, when it has a centroid, is unresolved, and was updated within 6 minutes.
  The default `started_at` lower bound is 6 hours ago (`since` overrides it).
  Send all of `west`, `south`, `east` and `north` to filter by a finite box. No active GTFS
  snapshot → 404; known feed with nothing in the window → 200 `[]`. `resolved` rows and null coordinates
  stay out of this list.
- **SignalR map (3.5 / ADR-0017).** Hub at `/hubs/vehicles`: `Subscribe(feedId, west?, south?, east?, north?, routeId?)`
  (one subscription per connection; bbox and/or route). Route-only Subscribe, and a Subscribe with neither bbox
  nor route, use a feed covering box (`hsl` / `entur-sky` / `mbta`) for the GEO query, then filter by `routeId`
  when present. A ~100 ms ticker reads Redis GEO + hashes, drops ferry and rail vehicles using the active GTFS
  `route_type`, and pushes `vehicleDelta` `{ added, updated, removed }` to that connection only — never city-wide
  broadcast (ADR-0018). Each map vehicle carries `nextStopId` from the Processor schedule when resolved.
  GEO search over-fetches so expired hashes cannot fill the 500-vehicle frame. Max bbox span
  0.5° (covering boxes may be larger); max 500 vehicles/frame. Redis
  backplane is registered even for a single API process. Each `Subscribe` bumps a per-connection generation so
  an in-flight tick cannot overwrite the cleared last-sent snapshot. The `web/` Vite app proxies this hub in
  Aspire and re-subscribes on pan/zoom and reconnect.
- **Route stops.** `GET …/routes/{routeId}/stops` returns distinct boarding-stop ids (`location_type` 0) served by
  that route. Unknown route or missing GTFS snapshot → 404.
- **Paths.** Versioned under `/api/v1/feeds/{feedId}/…`. OpenAPI document at `/openapi/v1.json`. Health at `/health`.

## Internal ETA prediction

Set `Eta__BundleDirectory` to an exported [ONNX bundle](../../ml/README.md#export-and-verify-onnx).
The API loads the configured bundle at startup. The RPC is
`transitpulse.eta.v1.ArrivalPrediction/Predict`. See the [protobuf contract](Eta/arrival_prediction.proto)
and [feature schema](../../ml/eta_feature_schema.json). The caller supplies the decision time,
scheduled stop occurrence and named features available at that decision. Booleans are 0 or 1.
Omit optional features to encode them as NaN.

The reply includes the ETA in seconds, absolute predicted arrival and model version.
Missing required features, decision time or target return `FAILED_PRECONDITION`. Invalid
values, identity or schema version return `INVALID_ARGUMENT`. Without a configured bundle
the RPC returns `UNAVAILABLE`.

The RPC records the forecast before replying. Retries for the same decision time,
model version and stop occurrence return the first stored ETA. The schedule baseline
uses the supplied schedule time and current delay. Callers can also supply the
official forecast's receipt and arrival times. Its receipt must be at or before
the decision.

The vehicle card requests `GET /api/v1/feeds/{feedId}/vehicle-eta?vehicleId=<id>`
for `hsl`, `entur-sky` and `mbta`. The API reads the latest enriched vehicle
snapshot from Redis, builds `eta-features-v1` in that feed's time zone and uses
the same inference and forecast store as gRPC. It returns the target trip and
stop, forecast and expiry times, model version and schedule plus delay when
available. It returns 404 for an unsupported feed, disabled model, unavailable
next stop, standing vehicle or a position older than the feed freshness limit:
30 seconds for Helsinki and 60 seconds for Bergen and Boston. The current
projection includes same-route, same-direction nearby vehicles and source speed
and delay. Historical motion and external context features are omitted on this
path. Official forecasts remain available in the Helsinki archive replay.

`GET /api/v1/eta/quality?asOf=<UTC timestamp>` reports the preceding hour of decisions,
grouped by feed and model version. The default cutoff is now. It returns prediction
and match counts, model MAE and paired MAEs for the schedule and official baselines.
The comparator uses a subsequent Processor arrival within 30 minutes at the same
vehicle's scheduled stop occurrence. A group is `degraded` when the model's paired
MAE exceeds the schedule baseline and the group has at least 30 distinct paired
arrivals. With a configured model the API checks once per minute and logs a warning
when a group enters that state.

gRPC requires HTTP/2. For a local plaintext listener, configure a dedicated HTTP/2
endpoint alongside the HTTP endpoint, using an available port for each.

```powershell
$env:Kestrel__Endpoints__Http__Url = 'http://localhost:5122'
$env:Kestrel__Endpoints__Http__Protocols = 'Http1'
$env:Kestrel__Endpoints__Eta__Url = 'http://localhost:5123'
$env:Kestrel__Endpoints__Eta__Protocols = 'Http2'
```
