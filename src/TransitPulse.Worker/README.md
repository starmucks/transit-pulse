# TransitPulse.Worker development notes

- **Jobs in one process:** GTFS import, `StopEventSink`, `AnomalyEventSink`, `PositionSink`,
  `IncidentDetectionService` (ADR-0019) → `IncidentAlertFanout` into `alert_outbox`, `AlertDispatchService` → Redis
  SET NX (`inflight:`/`done:`) → `IMessengerChannel`, and optional `TelegramBotService` long polling when
  `Telegram:BotToken` is set (stage 5.5). After a successful send the dispatcher never Releases Redis
  (`EnsureDoneAfterSendAsync`); reclaim Inspects a lost claim and suppresses or requeues. Empty token keeps
  `LoggingMessengerChannel` and skips the bot host (no public webhook required). AppHost passes
  `Telegram__BotToken` from user-secret `Telegram:BotToken`. One bot token must have a single long-poller
  (do not run two Worker replicas with the same token). `/subscribe` resolves GTFS `route_id` or unique
  short name; stop match uses active GTFS coords within ~750 m.
- **Schema first.** The importer and sinks call `SchemaMigrator` on start; the advisory lock serialises them.
- **Upsert by event id** (`StopEventStore`, `AnomalyEventStore`). Kafka delivery is at-least-once, so a Processor restart
  may repeat an event; the id is deterministic and the second write must not create a second row (ADR-0014).
- **Thinned positions** (`PositionSink`, ADR-0015 / ADR-0018): hot Redis thinner (~250 ms event time) and warm Timescale
  thinner (10 s) share one consume loop; buffers flush about every 100 ms (**Redis then Postgres**); Kafka offsets still
  commit on `Kafka:CommitInterval`. When a flush overruns the interval the next deadline is rearmed from completion
  time so the buffer can refill. `ON CONFLICT DO NOTHING` on warm PK; GEO member overwrite on Redis.
- **Commit offsets only after a successful write.** An automatic commit would lose an event that never reached storage.
- **Latest map update per vehicle per Redis flush.** Within each flush the Worker keeps the last accepted update per
  feed and vehicle so the map sees current attributes and ETA without writing every thinned hot point. Earlier points
  in the same flush remain eligible for Timescale history. A failed Redis write retains the group for retry.
- **Stop-event batches.** After one blocking poll the sink drains up to 15 more buffered records without waiting, then
  writes them in one `StopEventStore` transaction. Offsets advance only after the group succeeds. Parse errors fall
  back to per-record upserts; a PostgreSQL error leaves offsets uncommitted for replay.
- **Flush telemetry.** `transitpulse.worker.positions_operation_duration` records successful Redis and Timescale
  flushes and Kafka offset commits. `transitpulse.worker.positions_flush_batch_size` records the position count passed
  to each store. The `operation` values are `redis_flush`, `timescale_flush` and `kafka_commit` (duration only).
- **Kafka and Redis are required.** The AppHost passes `Kafka:BootstrapServers` and the `redis` connection; without them
  the host fails validation on start. Three consumer groups (`GroupId`, `PositionsGroupId`, `AnomalyGroupId`) must differ.
