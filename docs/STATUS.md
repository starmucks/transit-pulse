# Статус проекта

> Обновляется в конце каждой сессии. Не длиннее одного экрана.

**Обновлено:** 2026-11-30 · **Этап:** 4 · следующая задача **4.5 (#106) опционально** или закрытие этапа

## Сделано (сессия 2026-11-30)
- **4.4 (#105):** `GET …/feeds/{feed}/punctuality` + панель сравнения трёх городов на карте (UTC day из CAGG).
- **4.3 (#104) на main (#114):** переключатель городов; covering box по feed; live Aspire ≤ 2 мин.
- **4.2 (#103/#113):** мультифид Processor; сверка arr/dep vs GTFS — `docs/benchmarks.md`.
- **4.1 (#102/#111):** GTFS Bergen/Boston в том же импортёре; NeTEx не нужен.

## Следующий шаг
1. Приёмка этапа 4 / опционально **4.5 (#106)**; иначе закрытие этапа.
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
- Entur/MBTA — poll 30 s / 15 s: на карте рывки, не «видео» как у HSL MQTT.

## Открытые вопросы
- Нужен ли 4-й город (#106) в этапе 4 или перенос.
- Конкретный pay-per-use провайдер/домен для [#101](https://github.com/starmucks/transit-pulse/issues/101).
- Пороги детектора по видам транспорта; C3 по городам при возрасте Entur.
- C5, исключить окна: 17.10 18–19Z; 20.10 06Z – 21.10 19Z; 05.11 06–07Z; 06.11 18:56 – 08.11 03:38; 09.11 13:40 – 13.11 09:35; 13.11 11:40–19:54 HSL неполный; 22.11 ~12–21Z сеть хостера; **25.11 ~06Z→… сеть хостера (открыто)**.
