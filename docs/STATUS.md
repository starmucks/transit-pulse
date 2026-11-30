# Статус проекта

> Обновляется в конце каждой сессии. Не длиннее одного экрана.

**Обновлено:** 2026-11-30 · **Этап:** 5 · следующая задача — **5.1** [#119](https://github.com/starmucks/transit-pulse/issues/119)

## Сделано (сессия 2026-11-30)
- **Этап 5 открыт:** [stage-5.md](stages/stage-5.md) утверждена; issues #119–#124; milestone Stage 5; #106 = бэклог 5.7.
- **Этап 4 закрыт:** milestone Stage 4 closed; tag/release [v0.4](https://github.com/starmucks/transit-pulse/releases/tag/v0.4).
- **4.4 (#116), 4.3 (#114), 4.2 (#113), 4.1 (#111)** на main.
- Ранее: этап 3; C3 p95 1.22 s.

## Следующий шаг
1. **5.1** [#119](https://github.com/starmucks/transit-pulse/issues/119) — схема аномалий/инцидентов + `AnomalyEventSink`.
2. Далее 5.2–5.6: Digitraffic → детектор → алерты/Telegram → карта ([stage-5](stages/stage-5.md)).
3. [#101](https://github.com/starmucks/transit-pulse/issues/101) публичный хост — параллельно, когда есть провайдер.

## Известные проблемы
- Сеть хостера сборщика теряет пакеты (инцидент 25.11 ~06Z→…; как 22.11).
- Фаза A: добить оплаченный период и свернуть always-on сбор (без замены VPS) — ADR-0016.
- `StopEventSink` пока не пишет `delay_sec` → CAGG on-time/avg часто нули/`null` / UI `—`.
- C3 p95 &lt; 2 s **достигнута** локально (1.22 s, 2026-11-27); держать consumer groups на tip при cold start Aspire.
- CI: `Replay.Tests` SIGSEGV (exit 139) sticky на VM — pin `ubuntu-24.04`, matrix + `replay-gate`.
- Aspire AppHost: Kafka advertise/bootstrap — `127.0.0.1:19092` (Windows `localhost`→`::1`); demo compose ещё с `localhost`.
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
