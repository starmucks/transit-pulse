# Этап 5. Инциденты и алерты

> **Статус:** закрыт 2026-12-05 (приёмка 2026-12-04) · **Срок:** неделя 5–6 (бриф) · **Бриф:** §10 «Этап 5», §2.2 C4, §6.7–6.8 · **Milestone:** `Stage 5 — Incidents and alerts`

## Цель

Показать, почему на участке опаздывают сразу несколько линий: детектор инцидентов (правила + статистика), подтверждение дорожными сообщениями Digitraffic в Хельсинки, уведомления в Telegram без дублей, слой инцидентов на карте и панель оператора.

**Закрываемые цели брифа:** C4 (алерты не дублируются — доказано тестом); продуктовая цель «инциденты на карте + Telegram». Опирается на этапы 2–4 (bunching → `events.anomaly`, stop events / delay, три города на карте).

Уже есть: Processor публикует bunching в `events.anomaly`; Worker пишет GTFS / `events.stop` / `positions.enriched` / `anomaly_events` / `incidents`; Digitraffic traffic-message в архиве; outbox + Redis dedup + `IMessengerChannel`; Telegram long poll + подписки (5.5); API, слой инцидентов и панель оператора (5.6).

## Архитектура этапа (кратко)

```
Processor ──► events.anomaly (bunching) ──► Worker AnomalyEventSink ──► Timescale
stop_events / delays / CAGG ─────────────► Worker IncidentDetector ──► incidents
Digitraffic traffic-message ──► Ingestor archive ──► confirm (только hsl)
incidents ──► outbox + Redis SET NX ──► IMessengerChannel (Telegram)
incidents ──► API ──► web: слой карты + панель оператора
```

- Детектор живёт в **Worker** ([ADR-0009](../adr/0009-build-a-modular-monolith-with-four-deployable-units.md)); Processor остаётся источником bunching.
- Digitraffic на этапе 5 — только `traffic-message` для подтверждения кандидатов в Хельсинки. TMS / погода / камеры — не здесь.
- Правила детектора работают для всех трёх фидов; Digitraffic-confirm — только `hsl`.
- Официальные Alerts/SX остаются в сыром архиве; на карту в этапе 5 не выносим (инструменты LLM — этап 7).
- Локально Telegram — long polling в Aspire; outbox + Redis dedup для исходящих; webhook+HMAC — контракт готов, публичный URL не блокер приёмки.
- UI — слой на карте + боковая панель в `web/`; отдельное SPA нет.
- [#106](https://github.com/starmucks/transit-pulse/issues/106) (4-й город) и [#101](https://github.com/starmucks/transit-pulse/issues/101) (публичный хост) — вне критериев приёмки этапа.

## Задачи

### 5.1 Схема аномалий/инцидентов + AnomalyEventSink (#119)
- [x] Миграция Timescale: хранение anomaly events и таблица `incidents` (черновик под детектор); через `SchemaMigrator` (ADR-0008).
- [x] Worker: consumer `events.anomaly` → upsert, как у `StopEventSink`; повтор at-least-once не дублирует строки.
- [x] Метрики sink (записано / ошибки / lag).

**Готово, когда:** интеграционный или store-тест поднимает миграцию и пишет bunching из фикстуры без дублей при повторной доставке.
- Migration and repeat-upsert coverage passed in `AnomalyEventStoreTests`. [PR #126](https://github.com/starmucks/transit-pulse/pull/126)

### 5.2 Digitraffic traffic-message в Ingestor (#120)
- [x] HTTP-фид `tie.digitraffic.fi` traffic messages: заголовок `Digitraffic-User`, gzip, архив Parquet как у прочих HTTP-фидов ([data-sources](../data-sources.md)).
- [x] Доступ к сообщениям для детектора (архив и/или нормализованное чтение — без отдельного сервиса).
- [x] Контрактный тест на сохранённой фикстуре ответа.

**Готово, когда:** на Aspire за час появляются файлы архива traffic-message; тест на фикстуре зелёный.
- Feed registration and GeoJSON fixture tests passed in [PR #127](https://github.com/starmucks/transit-pulse/pull/127). The local `digitraffic-traffic-20261201T19Z-0.parquet` copy contained two readable GeoJSON FeatureCollections.

### 5.3 Детектор инцидентов в Worker (#121)
- [x] Правила + z-score задержки на участке/час + корреляция нескольких линий в одной точке → запись в `incidents`.
- [x] Подтверждение кандидатов сообщениями Digitraffic для `hsl` (статус confirmed / unconfirmed).
- [x] Unit-тесты на фикстурах; ADR этапа (модель инцидента, размещение в Worker).

**Готово, когда:** на live или replay HSL есть ≥ 1 инцидент (confirmed или честно unconfirmed); метод и пороги зафиксированы в PR / benchmarks при необходимости.
- ✅ 2026-12-01 Aspire: `hsl/e53a+e53b/20261201T1900Z` → `unconfirmed` (warm seed; live Kafka — Redpanda SIGSEGV). Id-slot / absolute-only-thin / distinct vehicles / single-linkage — `fix/stage-5-review-debts`.

### 5.4 Канал алертов: IMessengerChannel, dedup, outbox (#122)
- [x] Интерфейс `IMessengerChannel`; бизнес-логика подписок отделена от транспорта мессенджера.
- [x] Дедуп исходящих: Redis `SET NX` + TTL.
- [x] Outbox + retry с backoff (подпись HMAC для будущего webhook — контракт готов).

**Готово, когда:** тест доказывает, что повторная доставка одного события не порождает второе уведомление (C4).

### 5.5 Telegram-бот: подписки и доставка (#123)
- [x] Бот (`Telegram.Bot`): подписка на линию / остановку / дни / окно / порог задержки.
- [x] Доставка уведомлений об инцидентах через канал из 5.4; long polling в Aspire; токен — user-secrets.
- [x] Регистрация в AppHost без обязательного публичного URL.

**Готово, когда:** локально: подписаться → получить уведомление на инцидент (или синтетическое событие в тесте e2e).
- ✅ Синтетический e2e: `IncidentAlertFanoutTests` — подписка → один outbox row с C4 dedup key; matcher unit-тесты;
  stop-fanout + GTFS short-name resolve. Радиус остановки — 750 m (`IncidentAlertMatcher.StopMatchRadiusMetres`).

### 5.6 API, слой на карте, панель оператора (#124)
- [x] REST `…/incidents` (feed-scoped, bbox или активные); без нового сервиса.
- [x] MapLibre: слой инцидентов; боковая панель оператора (список + детали).
- [x] Состояния пусто / загрузка / ошибка; клик по остановке HSL проверен в Chrome.

**Готово, когда:** локально за ≤ 2 минуты на карте видны реальные (или детекторные) инциденты выбранного города.
- 2026-12-04: six seeded HSL observations produced `hsl/55+9/20261204T1830Z` (`unconfirmed`). The marker opened its details in Chrome 6 seconds after seeding via the Worker, TimescaleDB and API.
- Review checks cover incident freshness across detector slots, marker clicks where an incident overlaps an HSL stop, and marker visibility beside the operator panel at 720 px and 390 px.
- Replay of the 2026-11-26 19:00–19:58 UTC HSL window used Processor enrichment, the archived 2026-11-25 GTFS snapshot and the corrected baseline. Across the window and its available history, 382,938 warm rows were written, including 341,809 schedule matches and 12,432 delay fallbacks. The detector found no incident at its default thresholds in this window. [Mobility Database HSL archive](https://mobilitydatabase.org/feeds/gtfs/mdb-865)
- A replay of archived HSL HFP positions from 2026-10-27 06:00–07:00 UTC passed through the normalizer and Processor. The replay wrote 23,404 warm positions. Processor used source route and delay values because the available GTFS snapshot did not cover October 27. At 07:00 UTC, the Worker used its default thresholds and the absolute-delay rule for a thin baseline to create `hsl/1025+1030/20261027T0645Z`. The two routes averaged 382 seconds of delay. The incident was `unconfirmed` in the offline replay. Chrome opened its details from the MapLibre marker 2 seconds after the API returned it.

### 5.7 Опционально: 4-й город + ADR push vs pull (#106)
- [x] Deferred to the backlog. [#106](https://github.com/starmucks/transit-pulse/issues/106) stays open.

**Готово, когда:** (если берём) ADR Accepted и 4-й feed на карте; иначе issue переносится или остаётся бэклогом.

## Критерии приёмки этапа (бриф §10)

- [x] Реальные инциденты появляются на карте (задача 5.6 + данные 5.3).
- [x] Повторная доставка события не порождает второе уведомление — автоматический тест (задача 5.4).

## Closure

- Required issues #119–#124 are closed. The acceptance evidence and baseline fix are on `main` via [PR #135](https://github.com/starmucks/transit-pulse/pull/135).
- [Release v0.5](https://github.com/starmucks/transit-pulse/releases/tag/v0.5) · [Release notes](../releases/v0.5.md) · [Stage 5 milestone](https://github.com/starmucks/transit-pulse/milestone/6)

## ADR этапа

- [ADR-0019](../adr/0019-detect-corridor-incidents-in-the-worker.md) — детектор в Worker, модель `incidents`, Digitraffic confirm только для HSL; outbox/dedup — этап 5.4. Опираемся на [ADR-0009](../adr/0009-build-a-modular-monolith-with-four-deployable-units.md).

## Решения (утверждены 2026-11-30)

1. Детектор в Worker; Processor — только bunching → `events.anomaly`.
2. Digitraffic этапа 5 — только traffic-message; confirm только `hsl`.
3. Правила детектора — для hsl / entur-sky / mbta; официальные Alerts/SX на карту не выносим.
4. Telegram локально — long polling; webhook не блокер приёмки.
5. UI — слой карты + панель в `web/`, не отдельное SPA.
6. #106 и #101 вне приёмки этапа 5.

## Риски

| Риск | Мера |
|---|---|
| Пороги z-score дают шум или тишину | Калибровка после 5.3; начать с консервативных порогов; open question в STATUS |
| Digitraffic молчит / нет ДТП рядом с кандидатом | Статус `unconfirmed` допустим для приёмки детектора |
| Нет BotFather-токена | 5.5 блокируется до user-secrets; 5.4 тестируется моком канала |
| Outbox без публичного webhook | Long poll закрывает локальное демо; HMAC-контракт для будущего хоста |
| CAGG / `delay_sec` часто null | Детектор опирается на enriched delay и stop events; не ждать идеального CAGG |

## Что нужно от автора

- ~~Утверждение этой спеки~~ (2026-11-30, план открытия этапа 5).
- Токен Telegram-бота (BotFather) в Aspire user-secrets перед приёмкой 5.5.
- Пороги по видам транспорта — можно уточнить после первых прогонов 5.3.
