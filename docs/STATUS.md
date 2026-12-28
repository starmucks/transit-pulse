# Статус проекта

> Итоговое состояние. Не длиннее одного экрана.

**Updated:** 2026-12-27 · **Проект завершён**

## Сделано
- Живая карта Хельсинки, Бергена и Бостона, карточки транспорта и остановок, инциденты и Telegram.
- Сырой архив Parquet + zstd, replay, Processor с checkpoint, Redis и SignalR для карты.
- Прогноз `eta-lgbm-v2` на карте и в архивном реплее. Отложенная выборка трёх городов: модель **38.6 s**, официальный прогноз **43.3 s** на 22 208 парных прогнозах. [Замер](benchmarks.md#eta-holdout-for-eta-lgbm-v2).
- Хельсинки, источник → браузер: p95 **1,197 ms** на вечернем прогоне трёх городов и **1,616 ms** на буднем пике после поправки часов. [Evidence](benchmarks.md#synced-clock-three-city-evening-hour).
- Живой прогон трёх городов: **810** позиций/с, группы опустели за 3.53 s. [Evidence](benchmarks.md#three-city-live-peak).
- Локальный compose и публичный сеанс Timeweb показывают живую карту; GTFS обновляется при старте. Пять story-реплеев открываются отдельно. [demo-compose](demo-compose.md) · [timeweb-demo](timeweb-demo.md) · [ADR-0022](adr/0022-run-the-public-demo-live-and-refresh-gtfs-on-start.md).
- Этапы 0–9 выполнены. README EN/RU, ADR и замеры опубликованы.

## Известные ограничения
- C3: synced off-peak 1,127 ms; synced evening three-city 1,197 ms; Dec-15 peak 1,616 ms after clock correction.
- CI: `Replay.Tests` SIGSEGV (exit 139) sticky на VM — pin `ubuntu-24.04`, 5-way matrix + `replay-gate`.
- Aspire AppHost: Kafka advertise/bootstrap — `127.0.0.1:19092` (Windows `localhost`→`::1`); demo compose ещё с `localhost`.
- Processor — singleton для слипания (ADR-0013).
- Привязка (ADR-0011): двусторонние улицы, скачки вперёд, поезда вне маршрута.
- Entur/MBTA — poll 30 s / 15 s: на карте рывки относительно HSL MQTT.
- CAGG за текущий UTC-день может отставать, пока не `refresh_continuous_aggregate`.
- На горизонтах длиннее двух минут официальный прогноз часто ближе модели.
- Timeweb: после трёх созданий VM за сутки четвёртое требует месячный баланс тарифа, даже если прежние VPS удалены. Лимит сбрасывается через 24 часа. [timeweb-demo](timeweb-demo.md).
