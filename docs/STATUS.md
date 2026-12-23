# Статус проекта

> Обновляется в конце каждой сессии. Не длиннее одного экрана.

**Updated:** 2026-12-16 · **Stage 8** · Telemetry and load testing

## Сделано
- **8.1.** Synced-clock three-city evening remasure: source→browser p95 **1,197 ms** (174,554 samples, NTP ±30 ms); Processor later hit Redis `WAITAOF` timeout. [Evidence](benchmarks.md#synced-clock-three-city-evening-hour).
- **Phase A ended** (ADR-0016): collector2 unreachable 2026-12-16 (SSH/ping timeout); no replacement always-on VPS.
- **CI:** Replay matrix widened to 5 attempts; `replay-gate` tolerates empty artifact download then fails on count (prefer full workflow rerun).
- **8.1.** Stop events carry `delay_sec` from Processor → Worker → `stop_events` so punctuality CAGG / UI are not stuck on null.
- **8.1.** Three-city peak browser p95 is **1,616 ms** after linear host-clock correction (raw 2,376 ms; host ~751–768 ms fast). [Evidence](benchmarks.md#peak-browser-latency). Off-peak synced live was 1,127 ms.
- **8.1.** Live Helsinki source→browser with a synchronized host clock: raw p95 **1,127 ms** (18,300 samples); NTP offset stayed within about ±12 ms before/after. [Evidence](benchmarks.md#live-helsinki-with-a-synchronized-host-clock).
- **8.1.** After unnest positions, stop `NpgsqlBatch` and flush rearm, ×10 HSL remasure (`opt15h`) drained in 445 s with peak positions lag ~157k (was ~1.34M on stop15h); Worker commit ~11.8k/s ≈ arrive ~12.0k/s. [Evidence](benchmarks.md#worker-write-path-under-ten-times-speed) · [chart](images/stage8-worker-opt15h.png).
- **8.1.** Position sink rearms an expired flush deadline after a slow write so the next interval can fill instead of flushing on the first new message.
- **8.1.** Stop-event grouped upserts send lock/delete/insert as one `NpgsqlBatch` per transaction so Timescale is not three round-trips per event under ×10.
- **8.1.** Warm `vehicle_positions` inserts use `INSERT … SELECT FROM unnest` (≤512 rows) so Timescale gets one set-based write per chunk under ×10.
- **8.1.** Stop-event sink drains up to 16 Kafka records per loop and upserts them in one store transaction (hot15h stop lag still ~57k / drain ~997 s without this).
- **8.1.** Position sink keeps the latest map update per vehicle per Redis flush so ×10 hot writes do not multiply by every thinned point.
- **8.1.** Processor event-time partition pacing (20 s / 10 s) bounds bunching pending and Redis checkpoints under ×10; Worker positions lag fell. [Evidence](benchmarks.md#event-time-partition-pacing-under-ten-times-speed).
- **8.1.** Ingestor now separates equal and older timestamps. [Archive verification](benchmarks.md#checking-timestamp-rejections-against-the-live-run) matched all three live feed totals.
- **8.1.** [Three-city peak](benchmarks.md#three-city-live-peak) sustained 810 positions/s. All groups drained within 3.53 s. Raw Helsinki p95 was 2,376 ms with the host clock about 760 ms fast.
- **8.1.** [Live Helsinki](benchmarks.md#live-helsinki-source-to-browser) reached 1,607 ms raw p95 across 18,114 updates off peak. The host clock was about 450 ms fast after capture.
- **8.3.** [Stop event GET p95](benchmarks.md#stop-event-request-profile) fell from 90-117 ms to 26 ms after reusing immutable catalogue rows. [Map measurements](benchmarks.md#mixed-map-viewports)
- **8.4.** [Helm replay](../deploy/helm/README.md) verified through the web proxy on local kind and in [GitHub Actions](https://github.com/starmucks/transit-pulse/actions/runs/49375059616/job/151957988736).
- **8.2.** [Public status page](stages/stage-8.md#public-service-status) verified locally. Public hosting remains in 8.4.
- **8.2.** [Kafka trace and write failure recovery](stages/stage-8.md#position-trace-and-recovery) verified in Tempo and Grafana.
- **8.2.** [Local Grafana dashboard](demo-compose.md#local-replay-dashboard) verified with four services and one map subscription. [Capture](stages/stage-8.md#82-telemetry-and-health-dashboard)
- **8.1.** The [peak hour at ×10](benchmarks.md#peak-hour-at-ten-times-speed) took 714.50 s to drain. Worker lag grew and C2 remains open. At ×1, both Worker variants had a median marker movement gap of 1.001 s. Scheduled release to render p95 was 1,008 ms in the control and 903 ms with the Redis buffer change. [Cadence](benchmarks.md#map-cadence-at-normal-replay-speed) · [×10 experiment](benchmarks.md#position-history-and-repeated-redis-writes)
- **Stage 7 complete.** Helsinki model forecasts are available on vehicle and stop cards. The archive demo compares three forecasts against the recorded arrival. [Acceptance](stages/stage-7.md#stage-acceptance) · [Release v0.7](https://github.com/starmucks/transit-pulse/releases/tag/v0.7)
- **Stage 6 complete.** The published Release API matched 120 versioned forecasts with archived arrivals. [Acceptance evidence](stages/stage-6.md#stage-acceptance) · [Release v0.6](https://github.com/starmucks/transit-pulse/releases/tag/v0.6)
- **6.7** API serves versioned ETA over internal gRPC with ONNX inference. [Stage 6 plan](stages/stage-6.md)
- **6.6** Verified the versioned ONNX ETA model in Python and .NET on 12,631 shared fixtures. [Stage 6 plan](stages/stage-6.md)
- **6.5** LightGBM MAE was 34.8 s on 10,504 paired holdout rows. [Stage 6 plan](stages/stage-6.md)
- **6.4** Verified the versioned ETA features on real Helsinki, Bergen and Boston replays. [Stage 6 plan](stages/stage-6.md)
- **6.3** The HSL pilot baseline comparison and exact holdout split are recorded in the [stage 6 plan](stages/stage-6.md).
- **6.2** HSL replay produced 23,115 labeled next-stop examples. The [stage 6 plan](stages/stage-6.md) records HFP agreement and official forecast coverage.
- **6.1** Archive inventory verified locally against `COVERAGE.md`. The HSL pilot and 518 candidate archive hours are recorded in the [stage 6 plan](stages/stage-6.md).
- Stage 5 acceptance is complete. [Release v0.5](https://github.com/starmucks/transit-pulse/releases/tag/v0.5) · [Release notes](releases/v0.5.md)
- **5.6** [#124](https://github.com/starmucks/transit-pulse/issues/124) / [#134](https://github.com/starmucks/transit-pulse/pull/134) merged: incidents API, map layer and operator panel. HSL warm-seed acceptance passed in Chrome.
- [#135](https://github.com/starmucks/transit-pulse/pull/135) merged. The detector baseline excludes the current observation window, and an incident from archived HSL data was verified in Chrome. [Stage 5 acceptance](stages/stage-5.md)
- **5.5** [#123](https://github.com/starmucks/transit-pulse/issues/123) / [#132](https://github.com/starmucks/transit-pulse/pull/132) merged: Telegram long poll + `alert_subscriptions` + fanout → outbox; token soft-required.
- **5.4** [#122](https://github.com/starmucks/transit-pulse/issues/122) / [#130](https://github.com/starmucks/transit-pulse/pull/130) merged: `IMessengerChannel`, `alert_outbox`, Redis `inflight:`/`done:`, C4.
- **5.3** долги: [#129](https://github.com/starmucks/transit-pulse/pull/129) + evidence `hsl/e53a+e53b/20261201T1900Z` unconfirmed.
- Ранее: **5.1–5.3** #126–#128; этап 4 = [v0.4](https://github.com/starmucks/transit-pulse/releases/tag/v0.4).

## Следующий шаг
1. [#101](https://github.com/starmucks/transit-pulse/issues/101) публичный хост: Timeweb NL-80, session start/stop in [timeweb-demo.md](timeweb-demo.md). Host rehearsal still needs approval.

## Известные проблемы
- Сбои сети хостера 22.11 и 25.11 зафиксированы в `COVERAGE.md` и исключены из окон обучения и оценки.
- C3: synced off-peak 1,127 ms; synced evening three-city 1,197 ms; Dec-15 peak 1,616 ms after clock correction.
- CI: `Replay.Tests` SIGSEGV (exit 139) sticky на VM — pin `ubuntu-24.04`, 5-way matrix + `replay-gate` (full `gh run rerun`, not `--failed`).
- Aspire AppHost: Kafka advertise/bootstrap — `127.0.0.1:19092` (Windows `localhost`→`::1`); demo compose ещё с `localhost`.
- Aspire Redpanda container SIGSEGV (exit 139) при cold start — live ingest рвётся; детектор 5.3 проверен через warm seed.
- Хук перед коммитом смотрит `$CLAUDE_PROJECT_DIR`, а не worktree.
- До route-keyed repartitioning (ADR-0013) Processor — singleton для слипания.
- Привязка (ADR-0011): двусторонние улицы, скачки вперёд, поезда вне маршрута.
- `PublishAot` выключает EventSource.
- Aspire AppHost: для user-secrets нужен Development / launch profile `https`.
- MapLibre **v6** под Vite — пустая карта; в `web/` зафиксирован **v5**.
- Entur/MBTA — poll 30 s / 15 s: на карте рывки, не «видео» как у HSL MQTT.
- CAGG за текущий UTC-день может отставать, пока не `refresh_continuous_aggregate`.

## Открытые вопросы
- Домен для HTTPS на Timeweb NL-80 ([#101](https://github.com/starmucks/transit-pulse/issues/101)); без домена сессия открывается по HTTP на IP.
- Пороги детектора инцидентов по видам транспорта (калибровка после 5.3).
- C3 по городам при возрасте Entur.
- C5 uses the outage notes from the archived `COVERAGE.md` through the [stage 6 inventory](../ml/README.md).
