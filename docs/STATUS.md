# Статус проекта

> Обновляется в конце каждой сессии. Не длиннее одного экрана.

**Обновлено:** 2026-12-01 · **Этап:** 5 · следующая задача — PR долгов 5.3 → **5.4** [#122](https://github.com/starmucks/transit-pulse/issues/122)

## Сделано (сессия 2026-12-01)
- **5.1–5.3** смержены (#126–#128); долги ревью в `fix/stage-5-review-debts`.
- Evidence 5.3 (Aspire 2026-12-01 ~19:27Z): `incidents` row `hsl/e53a+e53b/20261201T1900Z`, status **unconfirmed** (Worker detector; warm `vehicle_positions` seed — live Kafka blocked by Redpanda SIGSEGV 139).
- **5.4** [#122](https://github.com/starmucks/transit-pulse/issues/122) — WIP в stash; не в PR.
- Этап 4 = [v0.4](https://github.com/starmucks/transit-pulse/releases/tag/v0.4).

## Следующий шаг
1. PR `fix/stage-5-review-debts` → вернуть stash 5.4 [#122](https://github.com/starmucks/transit-pulse/issues/122) (claim/Redis ownership).
2. Далее **5.5–5.6**: Telegram → карта ([stage-5](stages/stage-5.md)).
3. [#101](https://github.com/starmucks/transit-pulse/issues/101) публичный хост — параллельно, когда есть провайдер.

## Известные проблемы
- Сеть хостера сборщика теряет пакеты (инцидент 25.11 ~06Z→…; как 22.11).
- Фаза A: добить оплаченный период и свернуть always-on сбор (без замены VPS) — ADR-0016.
- `StopEventSink` пока не пишет `delay_sec` → CAGG on-time/avg часто нули/`null` / UI `—`.
- C3 p95 &lt; 2 s **достигнута** локально (1.22 s, 2026-11-27); держать consumer groups на tip при cold start Aspire.
- CI: `Replay.Tests` SIGSEGV (exit 139) sticky на VM — pin `ubuntu-24.04`, matrix + `replay-gate`.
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
- Конкретный pay-per-use провайдер/домен для [#101](https://github.com/starmucks/transit-pulse/issues/101).
- Пороги детектора инцидентов по видам транспорта (калибровка после 5.3).
- C3 по городам при возрасте Entur.
- C5, исключить окна: 17.10 18–19Z; 20.10 06Z – 21.10 19Z; 05.11 06–07Z; 06.11 18:56 – 08.11 03:38; 09.11 13:40 – 13.11 09:35; 13.11 11:40–19:54 HSL неполный; 22.11 ~12–21Z сеть хостера; **25.11 ~06Z→… сеть хостера (открыто)**.
