<p align="right"><a href="README.md">English</a> · <strong>Русский</strong></p>

# Transit Pulse

Мониторинг городского транспорта в реальном времени для Хельсинки, Бергена и Бостона. Три несовместимых живых потока сходятся в один конвейер: сырой архив, потоковая обработка, живая карта, прогноз прибытия и инциденты на коридорах.

[![CI](https://github.com/starmucks/transit-pulse/actions/workflows/ci.yml/badge.svg)](https://github.com/starmucks/transit-pulse/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)

![Живая карта Хельсинки: цвет опоздания, итоги города и число инцидентов](docs/images/readme-helsinki-ru.png)

Каждая цифра пропускной способности, задержки и точности на этой странице измерена. Метод, машина и дата стоят рядом с числом в [docs/benchmarks.md](docs/benchmarks.md) и в заметках этапов.

## Экраны

![Выбранный автобус: следующая остановка и прогноз модели рядом с расписанием и опозданием](docs/images/readme-vehicle-ru.png)

Выбранный транспорт остаётся в центре. Карточка называет следующую остановку и, пока включён файл модели, показывает версионированный прогноз рядом с расписанием и текущим опозданием.

![Реплей архивного рейса маршрута 70 в Хельсинки: журнал сравнивает модель с обоими базовыми прогнозами](docs/images/readme-replay-ru.png)

Реплей открывается на паузе. Журнал записывает, что сделал транспорт, что видела модель и где модель оказалась ближе, чем расписание с опозданием и официальный прогноз.

## Что умеет система

- **Живая карта.** Хельсинки, Берген и Бостон открываются на одной карте. Транспорт приходит по SignalR и окрашен по опозданию. Карточка остановки показывает расписание и последние зафиксированные прибытия. Карточка транспорта показывает следующую остановку и, если включён файл модели, версионированный прогноз прибытия.
- **Три разных потока, одна модель.** Хельсинки присылает JSON по MQTT, Берген отдаёт инкрементальный SIRI-VM XML, Бостон возвращает protobuf GTFS-Realtime. Новый город — это новый адаптер. Processor, API и карта не меняются.
- **Остановки, опоздание и слипание.** Processor сопоставляет позицию с рейсом по расписанию, находит прибытие, отправление и проезд остановки и отмечает машины одного маршрута, которые сошлись слишком близко.
- **Архив и повтор.** Каждый ответ сохраняется как получен, в почасовых файлах Parquet. Тот же конвейер умеет проиграть архив, поэтому исправление можно проверить без живых источников.
- **Реплей прогноза.** Пять архивных рейсов сравнивают модель, официальный прогноз и расписание с текущим опозданием, а затем показывают фактическое прибытие. [Как открыть реплей](web/README.md#eta-replay).
- **Инциденты и уведомления.** Коридор отмечается, когда несколько маршрутов одновременно опаздывают сильнее обычного. В Хельсинки инцидент может подтвердить близкое дорожное объявление. Telegram отправляет сообщение через outbox, поэтому повторная доставка не создаёт второе уведомление.

## Архитектура

```mermaid
flowchart TB
  feeds["Открытые потоки<br/>HSL MQTT JSON · Entur SIRI-VM XML · MBTA GTFS-RT"]
  ingestor["Ingestor · .NET 10 Native AOT<br/>нормализация, дедупликация, архив"]
  archive[("Почасовой Parquet + zstd")]
  bus["Redpanda · positions.raw"]
  processor["Processor<br/>рейс, остановки, опоздание, слипание"]
  worker["Worker<br/>Timescale, инциденты, outbox Telegram"]
  api["API<br/>REST · SignalR · прогноз ONNX"]
  clients["Живая карта · страница статуса · Telegram"]

  feeds --> ingestor
  ingestor --> archive
  ingestor --> bus
  bus --> processor
  processor --> worker
  processor --> api
  worker --> api
  api --> clients
  worker --> clients
```

В системе четыре единицы развёртывания: Ingestor, Processor, Worker и API. Внутри это модульный монолит. Redis хранит горячее состояние карты. PostgreSQL с TimescaleDB и PostGIS хранит расписания, события остановок и прореженную историю позиций. Решения, которые изменили устройство системы, записаны в [архитектурных решениях](docs/adr/).

## Измеренные результаты

### Прогноз прибытия

Опубликованное сравнение относится к `eta-lgbm-v1` на зафиксированной отложенной выборке. Средняя абсолютная ошибка указана в секундах. Прогноз входит в пару только тогда, когда в момент решения были доступны и модель, и оба базовых способа.

| Выборка | Парные прогнозы | Модель | Расписание + опоздание | Официальный прогноз |
|---|---:|---:|---:|---:|
| Хельсинки, 2 декабря 2026, 08:15–08:35 UTC | 6 678 | 20,0 | 35,1 | 34,3 |
| Хельсинки, Бостон и Берген, первый эксперимент | 10 504 | 34,8 | 56,0 | 40,8 |

На хельсинкской выборке модель в целом оказалась ближе. Официальный прогноз и расписание с опозданием были ближе на нескольких более длинных горизонтах, а в полосе 10–20 минут всего 14 парных прогнозов. На бостонских строках первого эксперимента меньшая ошибка у официального прогноза: 52,6 с против 60,9 с у модели. [Таблица по горизонтам](docs/stages/stage-6.md#published-helsinki-holdout-results) · [таблица по городам](docs/stages/stage-6.md).

Реплеи в репозитории и compose-стек демо используют более поздний пакет `eta-lgbm-v2`. У этого пакета ещё нет опубликованной таблицы на отложенной выборке, поэтому цифры выше остаются за v1.

### Задержка, нагрузка и остановки

| Замер | Результат |
|---|---|
| Хельсинки, путь от источника до браузера, синхронизированные часы, 16 декабря 2026 | p95 **1 197 мс** по 174 554 выборкам |
| Будний пик трёх городов, 15 декабря 2026, с поправкой часов хоста | p95 от источника до браузера **1 616 мс** |
| Локальный k6, 60 подписок карты и 20 HTTP-читателей | HTTP p95 **49 мс** |
| События остановок HSL, будний утренний час, 4 ноября 2026 | найдено **92,92%** из 73 104 эталонных событий; абсолютный p95 **7,95 с** |
| Будний пик HSL, неделя архива 22–28 октября 2026 | около **1 540** сообщений MQTT/с |
| Живой прогон трёх городов, 15 декабря 2026 | **810** опубликованных позиций/с |

Прогон 15 декабря успевал за живым потоком трёх городов. Повтор пикового часа с десятикратной скоростью записан отдельно, и эта цель по пропускной способности пока открыта. [Замеры](docs/benchmarks.md) · [график k6](docs/images/stage8-k6.png).

![Частота обновлений карты и p95 паузы на шагах локального k6](docs/images/stage8-k6.png)

## Источники данных

| Город | Оператор | Формат | Доставка |
|---|---|---|---|
| Хельсинки | HSL | JSON, высокочастотные позиции | MQTT push |
| Берген | Entur / Skyss | SIRI-VM XML | Инкрементальный HTTP pull |
| Бостон | MBTA | GTFS-Realtime protobuf | Полный HTTP-снимок |

Лицензии, атрибуция и правила доступа: [docs/data-sources.md](docs/data-sources.md).

Transit data: © HSL ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)) · contains data under the Norwegian licence for Open Government data ([NLOD](https://data.norge.no/nlod/en/2.0)) distributed by Entur · MassDOT/MBTA (not affiliated or endorsed) · Fintraffic / digitraffic.fi (CC BY 4.0) · weather data by Open-Meteo.com (CC BY 4.0). Data has been processed and normalized by Transit Pulse.

## Запуск локально

Нужны [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) и Docker.

```shell
dotnet build TransitPulse.slnx
dotnet test --solution TransitPulse.slnx
```

AppHost поднимает PostgreSQL, Redis, Redpanda и сервисы. Панель открывается по адресу https://localhost:17100.

```shell
dotnet dev-certs https --trust
dotnet user-secrets set "Parameters:postgres-password" "<value>" --project src/TransitPulse.AppHost
dotnet user-secrets set "Parameters:redis-password" "<value>" --project src/TransitPulse.AppHost
dotnet run --project src/TransitPulse.AppHost
```

PostgreSQL записывает пароль в том данных при первом старте. Чтобы позже сменить секрет, нужно ещё выполнить `docker volume rm transit-pulse-postgres`. Эта команда удаляет локальную базу.

AppHost запускает Ingestor в режиме `full`, Processor, Worker, API и карту на Vite. Заметки по фронтенду: [web/README.md](web/README.md). Локальный compose-стек с повтором архива описан в [docs/demo-compose.md](docs/demo-compose.md). Публичного адреса демо пока нет. Порядок запуска хоста на один сеанс: [docs/timeweb-demo.md](docs/timeweb-demo.md).

<details>
<summary>Режимы Ingestor и команды архива</summary>

`Ingestor:Mode` выбирает, что делает Ingestor:

| Режим | Что делает |
|---|---|
| `archive` (по умолчанию) | Собирает потоки в сырой архив. Без Kafka. |
| `full` | Архив, нормализация и публикация в `positions.raw`. |
| `replay` | Читает `Replay:From` … `Replay:To` и публикует со скоростью `Replay:Speed`. |
| `dual` | Только локальное демо: живые потоки и повтор в одном процессе. |

```shell
dotnet run --project src/TransitPulse.Ingestor -- --stats data/archive
dotnet run --project src/TransitPulse.Ingestor -- --profile data/archive 2026-10-22 2026-10-29
dotnet run --project src/TransitPulse.Ingestor -- --profile-positions data/archive 2026-10-22 2026-10-29
```

Даты — сутки UTC, вторая дата не входит в интервал. Скрипты выкладки сборщика лежат в [deploy/collector/](deploy/collector/).

</details>

## Документация

- [Бриф проекта](PROJECT_BRIEF.md): цели, архитектура и план работ.
- [Архитектурные решения](docs/adr/).
- [Замеры](docs/benchmarks.md): измеренные числа и метод.
- [Заметки этапов](docs/stages/) и [ход работ](docs/progress.md).
- [Карта и реплей](web/README.md) · [обучение прогноза](ml/README.md) · [API](src/TransitPulse.Api/README.md).

## Лицензия

[MIT](LICENSE)
