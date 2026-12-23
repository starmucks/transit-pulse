import type { Locale } from './types'

/** Flat string table for map chrome, panels, status, and format helpers. */
export type MessageKey =
  | 'lang.ru'
  | 'lang.en'
  | 'lang.switcher'
  | 'controls.map'
  | 'controls.modes'
  | 'chrome.city'
  | 'chrome.actions'
  | 'chrome.github'
  | 'city.hsl'
  | 'city.entur-sky'
  | 'city.mbta'
  | 'tagline.route'
  | 'tagline.stop'
  | 'btn.incidents'
  | 'btn.replay'
  | 'btn.status'
  | 'legend.title'
  | 'legend.hint'
  | 'legend.delays'
  | 'legend.onTime'
  | 'legend.delayed'
  | 'legend.late'
  | 'legend.incident'
  | 'legend.modes'
  | 'legend.latency'
  | 'mode.bus'
  | 'mode.tram'
  | 'mode.metro'
  | 'mode.rail'
  | 'mode.ferry'
  | 'status.connecting'
  | 'status.reconnecting'
  | 'status.disconnected'
  | 'status.listening'
  | 'status.noVehicles'
  | 'status.noVehiclesOnRoute'
  | 'status.vehicles'
  | 'status.stopsLoading'
  | 'status.stopsFailed'
  | 'delay.unknown'
  | 'delay.onTime'
  | 'delay.sec'
  | 'delay.min'
  | 'delay.mins'
  | 'panel.loading'
  | 'panel.requestFailed'
  | 'panel.close'
  | 'vehicle.kicker'
  | 'vehicle.nextStop'
  | 'vehicle.positionAt'
  | 'vehicle.route'
  | 'vehicle.etaError'
  | 'vehicle.etaEmpty'
  | 'vehicle.calculated'
  | 'vehicle.scheduleDelay'
  | 'vehicle.close'
  | 'stop.kicker'
  | 'stop.close'
  | 'stop.upcoming'
  | 'stop.liveUnavailable'
  | 'stop.arrivalsError'
  | 'stop.arrivalsEmpty'
  | 'stop.observed'
  | 'stop.observedMeta'
  | 'stop.eventsError'
  | 'stop.eventsEmpty'
  | 'stop.nearby'
  | 'stop.nearbyMeta'
  | 'chrome.serverTime'
  | 'chrome.nextUpdate'
  | 'chrome.nextUpdateDue'
  | 'chrome.refreshEvery'
  | 'stop.notInGtfs'
  | 'stop.gtfsSchedule'
  | 'stop.imported'
  | 'stop.calculated'
  | 'event.arrival'
  | 'event.departure'
  | 'event.pass'
  | 'route.kicker'
  | 'route.close'
  | 'route.vehicles'
  | 'route.vehiclesError'
  | 'route.notInGtfs'
  | 'status.vehiclesOnRoute'
  | 'route.utcDay'
  | 'route.arrivals'
  | 'route.onTime'
  | 'route.avgDelay'
  | 'punctuality.title'
  | 'punctuality.selected'
  | 'punctuality.loading'
  | 'punctuality.unavailable'
  | 'punctuality.arrivals'
  | 'punctuality.onTime'
  | 'punctuality.avgDelay'
  | 'punctuality.compare'
  | 'punctuality.city'
  | 'punctuality.arrShort'
  | 'snapshot.localTime'
  | 'snapshot.vehicles'
  | 'snapshot.stops'
  | 'snapshot.routes'
  | 'snapshot.loading'
  | 'snapshot.unavailable'
  | 'incidents.title'
  | 'incidents.close'
  | 'incidents.refreshFailed'
  | 'incidents.empty'
  | 'incidents.noGtfs'
  | 'incidents.all'
  | 'incidents.status'
  | 'incidents.meanDelay'
  | 'incidents.started'
  | 'incidents.updated'
  | 'incidents.routes'
  | 'incidents.digitraffic'
  | 'incidents.status.confirmed'
  | 'incidents.status.unconfirmed'
  | 'incidents.status.candidate'
  | 'incidents.corridorTitle'
  | 'incidents.corridorSummary'
  | 'vehicle.lookingUp'
  | 'vehicle.missing'
  | 'status.back'
  | 'status.title'
  | 'status.apiHealth'
  | 'status.apiBlurb'
  | 'status.checking'
  | 'status.unavailable'
  | 'status.healthy'
  | 'status.degraded'
  | 'status.unhealthy'
  | 'status.activity'
  | 'status.lastSeconds'
  | 'status.noSamples'
  | 'status.subscriptions'
  | 'status.vehicleChanges'
  | 'status.updateErrors'
  | 'status.changesPerSecond'
  | 'status.peak'
  | 'status.now'
  | 'status.note.unavailable'
  | 'status.note.waiting'
  | 'status.note.noSubs'
  | 'status.note.quiet'
  | 'status.activityBlurb'
  | 'status.footer'
  | 'status.lastSample'
  | 'eta.back'
  | 'eta.title'
  | 'eta.select'
  | 'eta.advance'
  | 'eta.holdout'
  | 'eta.player'
  | 'eta.journal'
  | 'eta.play'
  | 'eta.pause'
  | 'eta.stepBack'
  | 'eta.stepForward'
  | 'eta.speed'
  | 'eta.journalEmpty'
  | 'eta.journalFilters'
  | 'eta.journalFilteredEmpty'
  | 'eta.stories'
  | 'eta.complete'
  | 'eta.kind.status'
  | 'eta.kind.see'
  | 'eta.kind.schedule'
  | 'eta.kind.forecast'
  | 'eta.kind.arrival'
  | 'eta.kind.compare'

type Dictionary = Record<MessageKey, string>

const en: Dictionary = {
  'lang.ru': 'RU',
  'lang.en': 'EN',
  'lang.switcher': 'Language',
  'controls.map': 'Map controls',
  'controls.modes': 'Vehicle modes',
  'chrome.city': 'City',
  'chrome.actions': 'Map actions',
  'chrome.github': 'Transit Pulse on GitHub',
  'city.hsl': 'Helsinki',
  'city.entur-sky': 'Bergen',
  'city.mbta': 'Boston',
  'tagline.route': 'Route {routeId} · live vehicles + punctuality',
  'tagline.stop': 'Stop {name}',
  'btn.incidents': 'Incidents',
  'btn.replay': 'Replay',
  'btn.status': 'Status',
  'legend.title': 'Legend',
  'legend.hint': 'Click a row to show or hide',
  'legend.delays': 'Delay',
  'legend.onTime': 'On time (≤1 min)',
  'legend.delayed': 'Delayed (1–3 min)',
  'legend.late': 'Late (>3 min)',
  'legend.incident': 'Incident',
  'legend.modes': 'Mode',
  'legend.latency': 'Source → map',
  'mode.bus': 'Bus',
  'mode.tram': 'Tram',
  'mode.metro': 'Metro',
  'mode.rail': 'Train',
  'mode.ferry': 'Ferry',
  'status.connecting': 'Connecting…',
  'status.reconnecting': 'Reconnecting…',
  'status.disconnected': 'Disconnected',
  'status.listening': 'Listening for vehicles…',
  'status.noVehicles': 'No vehicles on the map',
  'status.noVehiclesOnRoute': 'No vehicles on this route in view',
  'status.vehiclesOnRoute': '{count} on this route in view',
  'status.vehicles': '{count} vehicles on the map',
  'status.stopsLoading': 'Loading stops…',
  'status.stopsFailed': 'Stop catalogue failed to load',
  'delay.unknown': 'delay unknown',
  'delay.onTime': 'on time',
  'delay.sec': 's',
  'delay.min': 'min',
  'delay.mins': 'mins',
  'panel.loading': 'Loading…',
  'panel.requestFailed': 'Request failed',
  'panel.close': 'Close',
  'vehicle.kicker': 'Vehicle {id}',
  'vehicle.nextStop': 'Next stop',
  'vehicle.positionAt': 'Position at {time} · {delay}',
  'vehicle.route': 'Route {id}',
  'vehicle.etaError': 'Could not load the next-stop forecast.',
  'vehicle.etaEmpty': 'No fresh next-stop forecast for this vehicle.',
  'vehicle.calculated': 'Calculated {time}',
  'vehicle.scheduleDelay': 'Schedule + delay',
  'vehicle.close': 'Close vehicle panel',
  'stop.kicker': 'Stop',
  'stop.close': 'Close stop panel',
  'stop.upcoming': 'Upcoming arrivals',
  'stop.liveUnavailable': 'Some live forecasts are temporarily unavailable.',
  'stop.arrivalsError': 'Could not load upcoming arrivals.',
  'stop.arrivalsEmpty': 'No upcoming arrivals available.',
  'stop.observed': 'Observed events',
  'stop.observedMeta':
    'Recorded only when a matched trip enters the stop zone and stands (~30 m along the route). Nearby on the map is not enough.',
  'stop.eventsError': 'Could not load stop events.',
  'stop.eventsEmpty': 'No enter-and-stand arrivals recorded for this stop in the window.',
  'stop.nearby': 'Now near this stop',
  'stop.nearbyMeta': 'Within ~50 m on the map — not a recorded arrival yet.',
  'chrome.serverTime': 'Server {time}',
  'chrome.nextUpdate': 'Next update in {sec} s',
  'chrome.nextUpdateDue': 'Updating…',
  'chrome.refreshEvery': 'Refresh every {sec} s',
  'stop.notInGtfs': 'Stop not found in the active GTFS snapshot.',
  'stop.gtfsSchedule': 'GTFS schedule',
  'stop.imported': 'Imported ',
  'stop.calculated': 'Calculated ',
  'event.arrival': 'arrival',
  'event.departure': 'departure',
  'event.pass': 'pass',
  'route.kicker': 'Route',
  'route.close': 'Close route panel',
  'route.vehicles': '{count} vehicles on this route',
  'route.vehiclesError': 'Could not load live vehicles on this route.',
  'route.notInGtfs': 'Route not found in the active GTFS snapshot.',
  'route.utcDay': 'UTC day',
  'route.arrivals': 'Arrivals',
  'route.onTime': 'On time',
  'route.avgDelay': 'Avg delay',
  'punctuality.title': 'Punctuality · UTC day{day}',
  'punctuality.selected': '{city} for the UTC day',
  'punctuality.loading': 'Loading…',
  'punctuality.unavailable': 'Punctuality unavailable for this feed',
  'punctuality.arrivals': 'Arrivals',
  'punctuality.onTime': 'On time',
  'punctuality.avgDelay': 'Avg delay',
  'punctuality.compare': 'Compare cities',
  'punctuality.city': 'City',
  'punctuality.arrShort': 'Arr.',
  'snapshot.localTime': 'Local time',
  'snapshot.vehicles': 'Vehicles',
  'snapshot.stops': 'Stops',
  'snapshot.routes': 'Routes',
  'snapshot.loading': 'Loading…',
  'snapshot.unavailable': 'City snapshot unavailable',
  'incidents.title': 'Incidents',
  'incidents.close': 'Close incidents',
  'incidents.refreshFailed': 'Refresh failed. Showing last loaded incidents.',
  'incidents.empty': 'No active incidents.',
  'incidents.noGtfs': 'No active GTFS snapshot for this city.',
  'incidents.all': 'All incidents',
  'incidents.status': 'Status',
  'incidents.meanDelay': 'Mean delay',
  'incidents.started': 'Started',
  'incidents.updated': 'Updated',
  'incidents.routes': 'Routes',
  'incidents.digitraffic': 'Digitraffic message',
  'incidents.status.confirmed': 'confirmed',
  'incidents.status.unconfirmed': 'unconfirmed',
  'incidents.status.candidate': 'candidate',
  'incidents.corridorTitle': 'Delay on routes {routes}',
  'incidents.corridorSummary': 'Mean delay {delay} s across {count} routes.',
  'vehicle.lookingUp': 'Looking up this vehicle…',
  'vehicle.missing': 'This vehicle is not on the live map right now.',
  'status.back': '← Back to map',
  'status.title': 'Service status',
  'status.apiHealth': 'API health',
  'status.apiBlurb': 'Checks API access to the database and cache.',
  'status.checking': 'Checking…',
  'status.unavailable': 'Unavailable',
  'status.healthy': 'Healthy',
  'status.degraded': 'Degraded',
  'status.unhealthy': 'Unhealthy',
  'status.activity': 'Map activity',
  'status.lastSeconds': 'Last {n} s',
  'status.noSamples': 'No samples',
  'status.subscriptions': 'Subscriptions now',
  'status.vehicleChanges': 'Vehicle changes',
  'status.updateErrors': 'Update errors',
  'status.changesPerSecond': 'Changes per second',
  'status.peak': 'Peak {n}/s',
  'status.now': 'Now',
  'status.note.unavailable': 'Map activity unavailable. Retrying…',
  'status.note.waiting': 'Waiting for samples…',
  'status.note.noSubs': 'No active map subscriptions.',
  'status.note.quiet': 'No vehicle changes in this window.',
  'status.activityBlurb':
    'Counts additions, updates and removals across map subscriptions on this server. A vehicle can appear in more than one view.',
  'status.footer': 'Refreshes every 5 seconds while visible.',
  'status.lastSample': ' Last map sample at {time}.',
  'eta.back': 'Live map',
  'eta.title': 'ETA replay',
  'eta.select': 'Select vehicle',
  'eta.advance': 'Advance to observed arrival',
  'eta.holdout': 'Holdout results',
  'eta.player': 'Player',
  'eta.journal': 'Journal',
  'eta.play': 'Play',
  'eta.pause': 'Pause',
  'eta.stepBack': 'Step back',
  'eta.stepForward': 'Step forward',
  'eta.speed': 'Playback ×{speed}',
  'eta.journalEmpty': 'The journal starts with the trip.',
  'eta.journalFilters': 'Journal filters',
  'eta.journalFilteredEmpty': 'No messages of the selected kinds.',
  'eta.stories': 'Replay stories',
  'eta.complete': 'Trip finished',
  'eta.kind.status': 'Trip',
  'eta.kind.see': 'Model inputs',
  'eta.kind.schedule': 'Schedule + delay',
  'eta.kind.forecast': 'Forecast',
  'eta.kind.arrival': 'Arrival',
  'eta.kind.compare': 'Comparison',
}

const ru: Dictionary = {
  'lang.ru': 'RU',
  'lang.en': 'EN',
  'lang.switcher': 'Язык',
  'controls.map': 'Управление картой',
  'controls.modes': 'Виды транспорта',
  'chrome.city': 'Город',
  'chrome.actions': 'Действия',
  'chrome.github': 'Transit Pulse на GitHub',
  'city.hsl': 'Хельсинки',
  'city.entur-sky': 'Берген',
  'city.mbta': 'Бостон',
  'tagline.route': 'Маршрут {routeId} · транспорт и пунктуальность',
  'tagline.stop': 'Остановка {name}',
  'btn.incidents': 'Инциденты',
  'btn.replay': 'Реплей',
  'btn.status': 'Статус',
  'legend.title': 'Легенда',
  'legend.hint': 'Нажмите строку, чтобы показать или скрыть',
  'legend.delays': 'Опоздание',
  'legend.onTime': 'Вовремя (≤1 мин)',
  'legend.delayed': 'Опоздание (1–3 мин)',
  'legend.late': 'Сильно опаздывает (>3 мин)',
  'legend.incident': 'Инцидент',
  'legend.modes': 'Вид',
  'legend.latency': 'Источник → карта',
  'mode.bus': 'Автобус',
  'mode.tram': 'Трамвай',
  'mode.metro': 'Метро',
  'mode.rail': 'Поезд',
  'mode.ferry': 'Паром',
  'status.connecting': 'Подключение…',
  'status.reconnecting': 'Переподключение…',
  'status.disconnected': 'Нет связи',
  'status.listening': 'Ждём транспорт…',
  'status.noVehicles': 'На карте нет транспорта',
  'status.noVehiclesOnRoute': 'В кадре нет транспорта на этом маршруте',
  'status.vehiclesOnRoute': 'В кадре на маршруте: {count}',
  'status.vehicles': 'Транспорта на карте: {count}',
  'status.stopsLoading': 'Загрузка остановок…',
  'status.stopsFailed': 'Не удалось загрузить каталог остановок',
  'delay.unknown': 'опоздание неизвестно',
  'delay.onTime': 'вовремя',
  'delay.sec': 'с',
  'delay.min': 'мин',
  'delay.mins': 'мин',
  'panel.loading': 'Загрузка…',
  'panel.requestFailed': 'Ошибка запроса',
  'panel.close': 'Закрыть',
  'vehicle.kicker': 'Транспорт {id}',
  'vehicle.nextStop': 'Следующая остановка',
  'vehicle.positionAt': 'Позиция в {time} · {delay}',
  'vehicle.route': 'Маршрут {id}',
  'vehicle.etaError': 'Не удалось загрузить прогноз прибытия.',
  'vehicle.etaEmpty': 'Нет свежего прогноза для этой машины.',
  'vehicle.calculated': 'Рассчитано {time}',
  'vehicle.scheduleDelay': 'Расписание + опоздание',
  'vehicle.close': 'Закрыть панель транспорта',
  'stop.kicker': 'Остановка',
  'stop.close': 'Закрыть панель остановки',
  'stop.upcoming': 'Ближайшие прибытия',
  'stop.liveUnavailable': 'Часть онлайн-прогнозов временно недоступна.',
  'stop.arrivalsError': 'Не удалось загрузить прибытия.',
  'stop.arrivalsEmpty': 'Нет ближайших прибытий.',
  'stop.observed': 'Зафиксированные события',
  'stop.observedMeta':
    'Пишется только когда рейс въехал в зону остановки и остановился (~30 м вдоль маршрута). Близость на карте сама по себе не считается.',
  'stop.eventsError': 'Не удалось загрузить события остановки.',
  'stop.eventsEmpty': 'В этом окне нет зафиксированных прибытий (въезд + остановка).',
  'stop.nearby': 'Сейчас у остановки',
  'stop.nearbyMeta': 'В радиусе ~50 м на карте — это ещё не зафиксированное прибытие.',
  'chrome.serverTime': 'Сервер {time}',
  'chrome.nextUpdate': 'Обновление через {sec} с',
  'chrome.nextUpdateDue': 'Обновление…',
  'chrome.refreshEvery': 'Опрос каждые {sec} с',
  'stop.notInGtfs': 'Остановка не найдена в активном снимке GTFS.',
  'stop.gtfsSchedule': 'Расписание GTFS',
  'stop.imported': 'Импортировано ',
  'stop.calculated': 'Рассчитано ',
  'event.arrival': 'прибытие',
  'event.departure': 'отправление',
  'event.pass': 'проезд',
  'route.kicker': 'Маршрут',
  'route.close': 'Закрыть панель маршрута',
  'route.vehicles': 'Транспорта на маршруте: {count}',
  'route.vehiclesError': 'Не удалось загрузить транспорт на маршруте.',
  'route.notInGtfs': 'Маршрут не найден в активном снимке GTFS.',
  'route.utcDay': 'День UTC',
  'route.arrivals': 'Прибытия',
  'route.onTime': 'Вовремя',
  'route.avgDelay': 'Ср. опоздание',
  'punctuality.title': 'Пунктуальность · день UTC{day}',
  'punctuality.selected': '{city} за день UTC',
  'punctuality.loading': 'Загрузка…',
  'punctuality.unavailable': 'Пунктуальность для этого фида недоступна',
  'punctuality.arrivals': 'Прибытия',
  'punctuality.onTime': 'Вовремя',
  'punctuality.avgDelay': 'Ср. опоздание',
  'punctuality.compare': 'Сравнение городов',
  'punctuality.city': 'Город',
  'punctuality.arrShort': 'Приб.',
  'snapshot.localTime': 'Местное время',
  'snapshot.vehicles': 'Транспорт',
  'snapshot.stops': 'Остановки',
  'snapshot.routes': 'Маршруты',
  'snapshot.loading': 'Загрузка…',
  'snapshot.unavailable': 'Сводка города недоступна',
  'incidents.title': 'Инциденты',
  'incidents.close': 'Закрыть инциденты',
  'incidents.refreshFailed': 'Обновление не удалось. Показаны последние загруженные.',
  'incidents.empty': 'Активных инцидентов нет.',
  'incidents.noGtfs': 'Нет активного снимка GTFS для этого города.',
  'incidents.all': 'Все инциденты',
  'incidents.status': 'Статус',
  'incidents.meanDelay': 'Среднее опоздание',
  'incidents.started': 'Начало',
  'incidents.updated': 'Обновлено',
  'incidents.routes': 'Маршруты',
  'incidents.digitraffic': 'Сообщение Digitraffic',
  'incidents.status.confirmed': 'подтверждён',
  'incidents.status.unconfirmed': 'не подтверждён',
  'incidents.status.candidate': 'кандидат',
  'incidents.corridorTitle': 'Задержка на маршрутах {routes}',
  'incidents.corridorSummary': 'Среднее опоздание {delay} с на {count} маршрутах.',
  'vehicle.lookingUp': 'Ищем этот транспорт…',
  'vehicle.missing': 'Этого транспорта сейчас нет на живой карте.',
  'status.back': '← К карте',
  'status.title': 'Статус сервиса',
  'status.apiHealth': 'Состояние API',
  'status.apiBlurb': 'Проверка доступа API к базе и кэшу.',
  'status.checking': 'Проверка…',
  'status.unavailable': 'Недоступно',
  'status.healthy': 'Норма',
  'status.degraded': 'Снижено',
  'status.unhealthy': 'Неисправен',
  'status.activity': 'Активность карты',
  'status.lastSeconds': 'Последние {n} с',
  'status.noSamples': 'Нет выборок',
  'status.subscriptions': 'Подписок сейчас',
  'status.vehicleChanges': 'Изменений транспорта',
  'status.updateErrors': 'Ошибки обновления',
  'status.changesPerSecond': 'Изменений в секунду',
  'status.peak': 'Пик {n}/с',
  'status.now': 'Сейчас',
  'status.note.unavailable': 'Активность карты недоступна. Повтор…',
  'status.note.waiting': 'Ждём выборки…',
  'status.note.noSubs': 'Нет активных подписок на карту.',
  'status.note.quiet': 'В этом окне нет изменений транспорта.',
  'status.activityBlurb':
    'Считаются добавления, обновления и удаления по подпискам на этом сервере. Одна машина может попасть в несколько видов.',
  'status.footer': 'Обновление каждые 5 секунд, пока страница открыта.',
  'status.lastSample': ' Последняя выборка карты: {time}.',
  'eta.back': 'Живая карта',
  'eta.title': 'Реплей ETA',
  'eta.select': 'Выбрать транспорт',
  'eta.advance': 'Дойти до фактического прибытия',
  'eta.holdout': 'Результаты holdout',
  'eta.player': 'Проигрыватель',
  'eta.journal': 'Журнал',
  'eta.play': 'Пуск',
  'eta.pause': 'Пауза',
  'eta.stepBack': 'Шаг назад',
  'eta.stepForward': 'Шаг вперёд',
  'eta.speed': 'Проигрывание ×{speed}',
  'eta.journalEmpty': 'Журнал начнётся вместе с рейсом.',
  'eta.journalFilters': 'Фильтры журнала',
  'eta.journalFilteredEmpty': 'Нет сообщений выбранных видов.',
  'eta.stories': 'Записи реплея',
  'eta.complete': 'Рейс завершён',
  'eta.kind.status': 'Рейс',
  'eta.kind.see': 'Входы модели',
  'eta.kind.schedule': 'Расписание + задержка',
  'eta.kind.forecast': 'Прогноз',
  'eta.kind.arrival': 'Прибытие',
  'eta.kind.compare': 'Сравнение',
}

const tables: Record<Locale, Dictionary> = { en, ru }

/** Translate a key; unknown keys fall back to English then the key itself. */
export function translate(
  locale: Locale,
  key: MessageKey,
  vars?: Record<string, string | number>,
): string {
  let text = tables[locale][key] ?? tables.en[key] ?? key
  if (vars) {
    for (const [name, value] of Object.entries(vars)) {
      text = text.replaceAll(`{${name}}`, String(value))
    }
  }
  return text
}

/** BCP 47 tag for `toLocaleString` / `toLocaleTimeString`. */
export function localeTag(locale: Locale): string {
  return locale === 'ru' ? 'ru-RU' : 'en-GB'
}
