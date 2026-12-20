# TransitPulse.Infrastructure development notes

- **Reading a GTFS schedule keeps the version it chose.** In one transaction, `LOCK TABLE` the `gtfs.*` parents you read
  `IN ACCESS SHARE MODE` first, then choose the active `snapshot_id`, then read (`TripScheduleReader.ReadAsync`); or
  choose and read in one statement. Never keep a `snapshot_id` between reads. Otherwise an import drops the chosen
  version in between and the read returns nothing; REPEATABLE READ does not prevent it (ADR-0008).
- **Catalogue reads for the API** (`GtfsCatalogueReader`) use the same lock-then-active-snapshot rule on
  `routes` / `stops` / `trips` / `shapes` / `stop_times`. HybridCache keys must include that snapshot id (see `TransitPulse.Api`).
  Route stops are the distinct boarding stops of that route's trips.
- **The schedule read (`RunsOfDays`) changes only with a measurement on a real snapshot.** `MATERIALIZED` keeps its plan
  from flipping after `ANALYZE` (a 30 s timeout was measured); on the test slice every plan is instant, so tests cannot
  catch a slow one (`docs/benchmarks.md`, "Trip lookup").
- **The stop board** reads upcoming GTFS calls through the partial stop/arrival-time index.
  The importer builds it on the detached snapshot before attaching. The read applies service
  calendar exceptions, GTFS service-day offsets and matching observed arrivals.
- **`stop_events` is a Timescale hypertable** (partitioned by `at`, primary key `(id, at)`). Timescale forbids
  `UNIQUE (id)` without the time column, so `StopEventStore` takes `pg_advisory_xact_lock(hashtextextended(id))`,
  deletes any prior row for that id in a ±2 day window, then inserts. Kafka `events.stop` retention is 24 h, so
  repeats land in uncompressed chunks (compress after 7 days); do not expect delete+insert against compressed history.
  Nullable `delay_sec` feeds `punctuality_by_route_day`. The Processor fills it on
  `VehicleStopEvent` (schedule-derived for arrivals when available); `StopEventStore` persists it.
  The Worker exports `transitpulse.stop_events.write_duration` for the
  database operations and the complete upsert, from connection open through commit.
  In the grouped-write path, `batch_upsert` measures a transaction with multiple events and `upsert`
  measures a single event. The `write_batch` timer covers the lock, delete and insert statements sent together.
  The store orders writes by ID to acquire locks consistently and keeps the original delivery order for equal IDs.
  API stop-panel reads use `StopEventReader` (index `stop_events_feed_stop_at` on `(feed_id, stop_id, at DESC)`).
  Route and feed punctuality use `PunctualityReader` against the CAGG; missing days return zeros, not null.
  Feed rollups weight per-route averages by arrival counts.
- **`eta_predictions`** is a Timescale hypertable with 14-day retention. Its key covers
  the decision time, stop occurrence and model version. The quality reader joins to
  `stop_events` on the arrival ID and stop ID within 30 minutes of the decision.
  Corrected Processor events are reflected on the next read.
- **`vehicle_positions` is the warm thinned series** (hypertable by `observed_at`, 14-day retention, compress after 2 days).
  `VehiclePositionStore` sends up to 512 rows per `INSERT ... SELECT FROM unnest` in one transaction per flush, with
  `ON CONFLICT DO NOTHING` on `(feed_id, vehicle_id, observed_at)`.
  `VehicleGeoStore` keeps the hot map layer: GEO `transitpulse:geo:{feedId}` plus hash `transitpulse:vehicle:{feedId}:{vehicleId}`
  (TTL 120 s). Thinning and write order are ADR-0015. `VehicleViewportReader` GEOSEARCHes a bbox, joins hashes, and
  drops members without a live hash (SignalR map tick, ADR-0017). Each hash stores `next_stop_id` from the
  Processor schedule so the map can highlight the stop a vehicle is approaching. When the
  Processor resolved a schedule, the hash also carries the enriched position used by the
  vehicle ETA endpoint for Helsinki, Bergen and Boston. The viewport reader selects map
  fields directly, leaving the ETA payload for on-demand reads.
- **`anomaly_events` stores bunching from `events.anomaly`** (hypertable by `confirmed_at`, PK `(id, confirmed_at)`,
  compress 7 d / retention 90 d). `AnomalyEventStore` uses the same advisory-lock delete+insert window as stop events.
- **Digitraffic traffic announcements** are archived by the Ingestor as feed `digitraffic-traffic` (raw GeoJSON).
  `DigitrafficTrafficMessageReader` parses FeatureCollections (Point / LineString / MultiLineString centroids) for the
  stage 5.3 incident detector (no separate service).
- **`incidents`** (hypertable by `started_at`) is filled by the Worker corridor detector: `RouteDelaySampleReader` +
  Domain rules + optional Digitraffic confirm for `hsl`, then `IncidentStore` upsert (ADR-0019). Incident ids floor
  `windowStart` to a UTC slot so sliding ticks keep one row per route group within the slot. Rows store `mean_delay_sec` and
  `route_ids` for alert matching (stage 5.5). `IncidentReader` picks the latest update for each route group
  before filtering by status and optional bbox. The `started_at` lower bound keeps the scan on recent chunks.
- **`alert_subscriptions`** stores messenger-agnostic filters (chat, feed, route, optional stop, UTC days/window,
  delay threshold). `AlertSubscriptionStore` upserts by natural key (`NULLS NOT DISTINCT`). Stop coordinates come from
  active GTFS via `GtfsStopCoordinateReader`; `/subscribe` resolves route tokens via `GtfsRouteIdResolver`
  (exact `route_id` or unique short name).
- **`alert_outbox`** holds durable outbound alert intents (stage 5.4 / C4). `AlertOutboxStore` enqueues idempotently on
  `dedup_key` and claims due rows with `FOR UPDATE SKIP LOCKED` into `sending` + `lease_until` (null lease is reclaimable).
  `RedisAlertDedup` uses `SET NX` with `inflight:` / `done:` ownership values (short lease while sending, long TTL after
  send). After a successful send, `EnsureDoneAfterSendAsync` forces the `done:` barrier even if ownership was lost. A
  reclaim that loses SET NX inspects the key: `done` → suppressed, `inflight` → requeue without burning attempts. HMAC
  signing for a future webhook lives in Domain (`WebhookHmac`); delivery still goes through `IMessengerChannel`.
