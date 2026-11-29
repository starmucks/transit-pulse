# Статус проекта

> Обновляется в конце каждой сессии. Не длиннее одного экрана.

**Обновлено:** 2026-11-29 · **Этап:** 4 · следующая задача **4.3 (#104)**

## Сделано (сессия 2026-11-29)
- **4.2 (#103):** мультифид Processor + live enriched/stop events; сверка arr/dep vs GTFS timetable (entur 100 % ≤5 min; mbta 70 % ≤5 min, median ~+2.5 min) — `docs/benchmarks.md`.
- **4.1 (#102) на main:** `tools/fetch-gtfs-snapshots.ps1`; API — `mbta` 402/9735, `entur-sky` 434/23444; NeTEx не нужен.
- Ранее: этап 3 закрыт; C3 p95 1.22 s.

## Следующий шаг
1. **PR #103** (`feature/103-processor-bergen-boston`); затем **4.3 (#104)** переключатель городов.
2. [#101](https://github.com/starmucks/transit-pulse/issues/101) публичный хост — когда есть провайдер.

## Известные проблемы
- Сеть хостера сборщика теряет пакеты (инцидент 25.11 ~06Z→…; как 22.11).
- Фаза A: добить оплаченный период и свернуть always-on сбор (без замены VPS) — ADR-0016.
- `StopEventSink` пока не пишет `delay_sec` → CAGG on-time/avg часто нули/`null`.
- C3 p95 &lt; 2 s **достигнута** локально (1.22 s, 2026-11-27); держать consumer groups на tip при cold start Aspire.
- CI: `Replay.Tests` SIGSEGV (exit 139) sticky на VM — pin `ubuntu-24.04`, matrix из 3 свежих runner’ов + `replay-gate`.
- Aspire AppHost: Kafka advertise/bootstrap — `127.0.0.1:19092` (Windows `localhost`→`::1`); demo compose ещё с `localhost`.
- Хук перед коммитом смотрит `$CLAUDE_PROJECT_DIR`, а не worktree.
- До route-keyed repartitioning (ADR-0013) Processor — singleton для слипания.
- Привязка (ADR-0011): двусторонние улицы, скачки вперёд, поезда вне маршрута.
- `PublishAot` выключает EventSource.
- Aspire AppHost: для user-secrets нужен Development / launch profile `https`.
- MapLibre **v6** под Vite — пустая карта; в `web/` зафиксирован **v5**.

## Открытые вопросы
- Нужен ли 4-й город (#106) в этапе 4 или перенос.
- Конкретный pay-per-use провайдер/домен для [#101](https://github.com/starmucks/transit-pulse/issues/101).
- Пороги детектора по видам транспорта; C3 по городам при возрасте Entur.
- C5, исключить окна: 17.10 18–19Z; 20.10 06Z – 21.10 19Z; 05.11 06–07Z; 06.11 18:56 – 08.11 03:38; 09.11 13:40 – 13.11 09:35; 13.11 11:40–19:54 HSL неполный; 22.11 ~12–21Z сеть хостера; **25.11 ~06Z→… сеть хостера (открыто)**.
