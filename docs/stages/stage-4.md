# Этап 4. Все три города в продукте

> **Статус:** закрыт 2026-11-30 · **Срок:** ~3–4 дня (бриф: неделя 5) · **Бриф:** §10 «Этап 4», §2.2 C2a · **Milestone:** `Stage 4 — All three cities`

## Цель

Показать, что адаптерная архитектура работает: Берген и Бостон проходят тот же Processor/API/карту, что и Хельсинки, **без правок ядра** — только конфигурация, расписания и адаптеры. Переключатель городов на карте; сводка пунктуальности по городам.

**Закрываемые цели брифа:** C2a (доказательство адаптеров). Опирается на этапы 2–3 (HSL end-to-end).

Уже есть: Ingestor-адаптеры Entur/MBTA → `positions.raw`; GTFS-импортёр (HSL); Processor/карта на `hsl`. Нет: расписания Bergen/Boston в том же импортёре; Processor schedule/delay для этих фидов; city switcher / сравнение на UI.

## Архитектура этапа (кратко)

```
Entur / MBTA GTFS snapshots ──► Worker GtfsImport (тот же пайплайн)
positions.raw (все фиды)     ──► Processor (feed-scoped schedule + matching)
Redis GEO / Timescale        ──► API (feedId в путях уже есть)
web/                         ──► переключатель города + punctuality по городам
```

- Ядро Processor/API не ветвится «if city == …» в бизнес-логике: различия — в адаптерах, конфиге `Schedule:Feeds` (или legacy `Schedule:FeedId`) / TZ / service date и данных GTFS.
- Четвёртый город (Нидерланды) и ADR push vs pull — **опционально**, не блокер приёмки трёх городов.

## Задачи

### 4.1 GTFS Бергена и Бостона в том же импортёре (#102)
- [x] Снимки Entur (Bergen/Skyss) и MBTA в раскладке `{feed}/{stamp}.zip` + `.sha256`, как у HSL.
- [x] Импорт через существующий `GtfsImporter` / Worker без форка пайплайна; при дырах Entur GTFS — зафиксировать, нужен ли NeTEx (отдельное решение/ADR).
- [x] Проверка: маршруты/остановки читаются API `GET /api/v1/feeds/{feed}/…` для `entur-sky` (или канонический feed id) и `mbta`.

**Готово, когда:** на Aspire после импорта каталог обоих городов непустой; тест или ручная сверка количества routes/stops записана в PR.

✅ 2026-11-29: локальные снимки через `tools/fetch-gtfs-snapshots.ps1` (те же URL, что `gtfs-snapshot.sh`); Worker импортировал без правок ядра. Aspire API: `mbta` routes **402** / stops **9735**; `entur-sky` routes **434** / stops **23444**. Entur GTFS содержит routes/stops/trips/shapes/stop_times (+ `calendar_dates` без `calendar.txt`) — **NeTEx для 4.1 не нужен**.

### 4.2 Processor для Бергена и Бостона (#103)
- [x] Конфиг/мультифид: trip lookup, map matching, stop events, delay (у MBTA — из расписания, т.к. TU без delay), bunching — на тех же модулях, что HSL.
- [x] Регрессия на коротком срезе или контрактной выборке: stop events / delay согласуются с официальными данными «в разумных пределах» (метод в PR).
- [x] Метрики и consumer groups не ломают HSL-путь (unit + descriptor path; broken HSL stays `Malformed`).

**Готово, когда:** для каждого из двух городов есть измеренный прогон (replay или live) с ненулевыми enriched positions и хотя бы одним классом stop events; отличия от HSL задокументированы.

✅ 2026-11-29: один Processor, `Schedule:Feeds` (hsl / entur-sky / mbta) + `StartupWait` 2 min в Aspire. Lookup: HSL-дескриптор; иначе GTFS `trip_id` через `FindByGtfsTripId` (только если id **не** похож на четырёхчастный дескриптор). Schedules: **hsl 56 919**, **entur-sky 23 012**, **mbta 39 278** runs. Live Aspire: `vehicle_positions` **entur-sky 2 925** / **mbta 10 014**; `stop_events` (раннее окно) entur-sky arr/dep/pass **2/4/67**, mbta **155/152/343**. AppHost Kafka `127.0.0.1:19092`. **Сверка с GTFS timetable** (3 h, `ScheduleDeviation`, join 100 %): entur-sky arrival n=16 median −26 s / p95 abs 201 s / **100 % ≤ 5 min**; mbta arrival n=1666 median +154 s / p95 680 s / 70 % ≤ 5 min — метод и таблица в `docs/benchmarks.md` «Stage 4.2 — stop events vs GTFS timetable». **Отличия от HSL:** trip id = GTFS id; MBTA delay только после arrival; нет hsl-stop эталона; TZ `Europe/Oslo` / `America/New_York`.

### 4.3 Переключатель городов на карте (#104)
- [x] UI: выбор города/feed → SignalR `Subscribe` с нужным `feedId`, центровка viewport, атрибуция источника.
- [x] Состояния загрузки/пусто/ошибка; HSL-путь не регрессирует.

**Готово, когда:** локально за ≤ 2 минуты можно переключить Helsinki ↔ Bergen ↔ Boston и увидеть машины (или честное «нет данных» на пустом окне).

✅ 2026-11-30: PR #114. Chrome Helsinki / Bergen / Boston; `?feed=`; covering box по feed для route-only Subscribe; live Aspire ≤ 2 мин (машины или «No vehicles in this view»).

### 4.4 Пунктуальность по городам и сравнение (#105)
- [x] Экран/панель: punctuality (или эквивалент из CAGG/REST) по выбранному городу; простое сравнение городов на одном дашборде.
- [x] Без новых сервисов; только API + `web/`.

**Готово, когда:** демо-сценарий «три города: карта + punctuality» проходит локально; цифры только из реальных запросов.

✅ 2026-11-30: `GET /api/v1/feeds/{feedId}/punctuality` (rollup CAGG); `CityPunctualityPanel` — выбранный город + таблица Helsinki/Bergen/Boston. On-time/avg могут быть нули/`—`, пока `StopEventSink` не пишет `delay_sec`.

### 4.5 Опционально: 4-й город + ADR push vs pull (#106)
- [x] **Не в этапе 4:** автор 2026-11-30 — пропуск; issue перенесён в milestone Stage 5 (бэклог). ADR 6a не открываем, пока не вернёмся к 4-му городу.

**Готово, когда:** (если берём в этап) ADR Accepted и на карте виден 4-й feed; иначе issue переносится.

## Критерии приёмки этапа (бриф §10)

- [x] Три города на карте и дашборде **без ветвления ядра «if city == …»**. Доказательства: #114 (switcher + карта), #116 (punctuality panel vs `GET …/feeds/{feed}/punctuality`); Processor — `Schedule:Feeds` + общий GTFS `trip_id` lookup (#113); API — feed-scoped covering box / feed punctuality без city-specific бизнес-логики. Адаптеры городов — с этапа 1, без переписывания.
- [x] На выборке задержки и прибытия в Бергене и Бостоне согласуются с расписанием GTFS в разумных пределах: #113 + `docs/benchmarks.md` «Stage 4.2 — stop events vs GTFS timetable» (entur-sky 100 % ≤ 5 min; mbta 70 % ≤ 5 min, median ~+2.5 min). Официального stop-event эталона как у HSL нет — метод зафиксирован в benchmarks.
- [x] C2a: новый город = адаптер + конфиг + GTFS: этап 4 провёл Entur/MBTA через тот же Worker/Processor/API/web (#111–#116) без форка пайплайна.

## ADR этапа

- **ADR 6a** (push vs pull) — не открыт: 4.5 отложена. Иначе новых ADR в этапе 4 не потребовалось (хватило ADR-0006 / GTFS-импорта).

## Решения (утверждены 2026-11-27)

1. Сначала **три города** (HSL, Entur Bergen, MBTA); 4-й город не блокер.
2. Публичный demo-хост (#101) **параллелен** этапу 4, не блокирует C2a.
3. NeTEx для Entur — только если GTFS-выгрузка недостаточна. **Решение 2026-11-29 (после 4.1):** `rb_sky-aggregated-gtfs.zip` достаточно для каталога и дальнейшего Processor; NeTEx не берём в этап 4.

## Риски

| Риск | Мера |
|---|---|
| GTFS Entur неполон для Bergen | Проверка на 4.1; NeTEx или урезанный scope |
| MBTA delay только из расписания | Уже известно с этапа 1; явно в UI/доках |
| Processor всё ещё singleton (bunching) | Не масштабируем на 3 города в одном процессе без ADR-0013; для демо — отдельные group/конфиг или один процесс с тремя фидами по ёмкости |
| Мало live-данных на Aspire | Replay golden / короткий archive slice на город |

## Что нужно от автора

- ~~Утверждение этой спеки~~ (2026-11-27).
- ~~Нужен ли 4-й город~~ → **пропуск**, #106 → Stage 5 (2026-11-30).
- ~~GTFS-снимки~~ — `tools/fetch-gtfs-snapshots.ps1` / коллектор.

## Закрытие

- 2026-11-30: задачи 4.1–4.4 на main (#111–#116); 4.5 deferred; критерии приёмки с доказательствами выше; draft notes `docs/releases/v0.4.md`. Тег `v0.4` и закрытие milestone — автором.
