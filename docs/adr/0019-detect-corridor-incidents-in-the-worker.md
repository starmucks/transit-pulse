# 0019. Detect corridor incidents in the Worker

- **Status:** Accepted
- **Date:** 2026-11-30

## Context

Stage 5 needs corridor incidents on the map and Telegram alerts without duplicating notifications (C4). Bunching already
lives in the Processor and lands in `events.anomaly` / `anomaly_events`. Digitraffic traffic announcements are archived
as `digitraffic-traffic`. The modular monolith (ADR-0009) puts alerts and incident detection in the Worker. Stage 5
decisions (2026-11-30): detector in the Worker; Digitraffic confirm only for `hsl`; official Alerts/SX stay out of the
product map until the LLM stage.

## Decision

1. **Detect in the Worker** on a timer against warm `vehicle_positions` (enriched `delay_sec`), not in the Processor and
   not on a new Kafka topic. Pure detection rules live in Domain; SQL sampling and `incidents` upsert live in
   Infrastructure.
2. **Rules:** per-route mean delay in a short window; z-score against the same route's recent same-hour baseline (with an
   absolute delay floor **only** when the baseline is thin); an elevated route needs **≥ N distinct vehicles** in the
   window (not raw thinned samples); an incident requires **≥ 2** elevated routes clustered by **single-linkage** within
   a few kilometres. The deterministic incident id floors `windowStart` to a UTC slot (default 15 minutes) so a sliding
   detection window does not mint a new id every tick. The baseline uses the tick's UTC hour and ends before the
   detection window begins.
3. **Confirm Digitraffic only for `hsl`:** the Worker fetches the same filtered traffic-announcement JSON the Ingestor
   archives (or an injected list in tests). A nearby recent announcement sets `confirmed` and `digitraffic_message_id`;
   otherwise `unconfirmed`. Other feeds write `unconfirmed` without Digitraffic.
4. **Alert delivery (stage 5.4):** outbound notifications use `IMessengerChannel`, Redis `SET NX` with
   `inflight:`/`done:` ownership values + TTL, and an outbox with `sending` lease reclaim (HMAC-ready for a future
   webhook). That work is separate from detection but follows this placement.

## Alternatives considered

- **Detect in the Processor on the hot path:** would couple map latency to corridor stats and still need Digitraffic
  I/O; ADR-0009 already assigns incidents to the Worker.
- **Confirm only from the Parquet archive:** correct historically, but Aspire Worker has no archive mount today; a live
  Digitraffic GET for confirm matches the archived URL and needs no shared volume for demos.
- **Single-route delay alerts as “incidents”:** noisier and weaker than the brief’s multi-line corridor signal.

## Consequences

- Thresholds will need calibration; silent Digitraffic still yields honest `unconfirmed` incidents (stage acceptance).
- Duplicate Kafka anomaly delivery remains collapsed by `AnomalyEventStore`; incident upserts use the same id window
  pattern as stop/anomaly events.
- Outbox/dedup land in 5.4; until then detection only fills `incidents` for the API/map (5.6).
