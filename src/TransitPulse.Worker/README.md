# TransitPulse.Worker development notes

- **Six jobs in one process:** GTFS import on a timer, `StopEventSink` on `events.stop`, `AnomalyEventSink` on
  `events.anomaly`, `PositionSink` on `positions.enriched`, `IncidentDetectionService` on a timer against warm delays
  (ADR-0019), and `AlertDispatchService` polling `alert_outbox` → Redis SET NX (`inflight:`/`done:`) →
  `IMessengerChannel` (stage 5.4 / C4). After a successful send the dispatcher never Releases Redis
  (`EnsureDoneAfterSendAsync`); reclaim Inspects a lost claim and suppresses or requeues.
  They share Postgres; Redis is required for the position GEO layer and alert dedup. They do not call each other.
  Until stage 5.5 the messenger is `LoggingMessengerChannel`; Telegram plugs in behind the same interface.
- **Schema first.** The importer and sinks call `SchemaMigrator` on start; the advisory lock serialises them.
- **Upsert by event id** (`StopEventStore`, `AnomalyEventStore`). Kafka delivery is at-least-once, so a Processor restart
  may repeat an event; the id is deterministic and the second write must not create a second row (ADR-0014).
- **Thinned positions** (`PositionSink`, ADR-0015 / ADR-0018): hot Redis thinner (~250 ms event time) and warm Timescale
  thinner (10 s) share one consume loop; buffers flush about every 100 ms (**Redis then Postgres**); Kafka offsets still
  commit on `Kafka:CommitInterval`. `ON CONFLICT DO NOTHING` on warm PK; GEO member overwrite on Redis.
- **Commit offsets only after a successful write.** An automatic commit would lose an event that never reached storage.
- **Kafka and Redis are required.** The AppHost passes `Kafka:BootstrapServers` and the `redis` connection; without them
  the host fails validation on start. Three consumer groups (`GroupId`, `PositionsGroupId`, `AnomalyGroupId`) must differ.
