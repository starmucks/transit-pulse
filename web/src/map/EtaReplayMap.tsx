import { useMemo, useState } from 'react'
import Map, { Marker, NavigationControl } from 'react-map-gl/maplibre'
import 'maplibre-gl/dist/maplibre-gl.css'
import { LanguageSwitcher } from '../i18n/LanguageSwitcher'
import { useLocale } from '../i18n/LocaleContext'
import { localeTag } from '../i18n/messages'
import { cityByFeedId, MAP_STYLE_URL } from './cities'
import replay from './helsinkiEtaReplay.json'

/** Shows the recorded next-stop forecasts for one archived vehicle. */
export function EtaReplayMap() {
  const { locale, t } = useLocale()
  const [selected, setSelected] = useState(false)
  const [arrived, setArrived] = useState(false)
  const clock = useMemo(
    () => new Intl.DateTimeFormat(localeTag(locale), {
      timeZone: 'Europe/Helsinki',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    }),
    [locale],
  )
  const replayDate = useMemo(
    () => new Intl.DateTimeFormat(localeTag(locale), {
      timeZone: 'Europe/Helsinki',
      dateStyle: 'medium',
    }).format(replay.decisionAt),
    [locale],
  )
  const forecasts = [
    { label: 'Transit Pulse', time: replay.modelArrival, detail: replay.modelVersion },
    { label: t('vehicle.scheduleDelay'), time: replay.scheduleAndDelayArrival },
    {
      label: 'HSL Trip Updates',
      time: replay.officialArrival,
      detail: `${t('stop.calculated')}${clock.format(replay.officialReceivedAt)}`,
    },
  ]
  const replayTime = arrived ? replay.observedAt : replay.decisionAt
  const location = arrived ? replay.stop : replay.position

  return (
    <div className="live-map">
      <Map
        initialViewState={{
          latitude: (replay.position.latitude + replay.stop.latitude) / 2,
          longitude: (replay.position.longitude + replay.stop.longitude) / 2,
          zoom: 14.8,
        }}
        mapStyle={MAP_STYLE_URL}
        attributionControl={false}
        style={{ width: '100%', height: '100%' }}
      >
        <NavigationControl position="bottom-right" showCompass={false} />
        <Marker latitude={replay.stop.latitude} longitude={replay.stop.longitude} anchor="bottom">
          <span className="replay-stop">{replay.stop.name}</span>
        </Marker>
        <Marker latitude={location.latitude} longitude={location.longitude} anchor="top">
          <button
            type="button"
            className="replay-vehicle"
            aria-label={t('eta.select')}
            aria-pressed={selected}
            onClick={() => setSelected(true)}
          >
            {replay.route}
          </button>
        </Marker>
      </Map>

      <header className="map-chrome">
        <h1 className="brand">{t('eta.title')}</h1>
        <p className="tagline">{t('city.hsl')} · {replayDate}</p>
        <p className="tagline" aria-live="polite">{clock.format(replayTime)}</p>
        <div className="city-switcher">
          <a className="city-switcher-btn" href="?">{t('eta.back')}</a>
          <button className="city-switcher-btn" type="button" onClick={() => setSelected(true)}>
            {t('vehicle.route', { id: replay.route })}
          </button>
          <LanguageSwitcher />
        </div>
      </header>

      {selected && (
        <aside className="side-panel" aria-label={t('eta.title')}>
          <header className="side-panel-header">
            <div>
              <p className="side-panel-kicker">
                {t('vehicle.route', { id: replay.route })} · {t('vehicle.kicker', { id: replay.vehicleId })}
              </p>
              <h2 className="side-panel-title">{replay.stop.name}</h2>
              <p className="side-panel-meta">
                {t('vehicle.nextStop')} · {clock.format(replay.decisionAt)}
              </p>
            </div>
            <button type="button" className="side-panel-close" aria-label={t('panel.close')}
              onClick={() => setSelected(false)}>×</button>
          </header>
          <dl className="event-list">
            {forecasts.map(({ label, time, detail }) => (
              <div className="event-row" key={label}>
                <dt>{label}{detail && <span className="side-panel-meta"> · {detail}</span>}</dt>
                <dd className="forecast-time">
                  {clock.format(time)}
                  {arrived && (
                    <span>
                      {' '}
                      · {Math.round(Math.abs(time - replay.observedAt) / 1000)} {t('delay.sec')}
                    </span>
                  )}
                </dd>
              </div>
            ))}
            {arrived && (
              <div className="event-row" role="status">
                <dt>{t('stop.observed')} · Transit Pulse Processor</dt>
                <dd className="forecast-time">{clock.format(replay.observedAt)}</dd>
              </div>
            )}
          </dl>
          <button className="city-switcher-btn" type="button" onClick={() => setArrived(!arrived)}>
            {arrived ? t('eta.back') : t('eta.advance')}
          </button>
          <a className="city-switcher-btn" href="https://github.com/starmucks/transit-pulse/blob/v0.6/docs/stages/stage-6.md#published-helsinki-holdout-results">
            {t('eta.holdout')}
          </a>
        </aside>
      )}
      <footer className="map-attribution">{cityByFeedId('hsl').attribution}</footer>
    </div>
  )
}
