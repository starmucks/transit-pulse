import { useState } from 'react'
import Map, { Marker, NavigationControl } from 'react-map-gl/maplibre'
import 'maplibre-gl/dist/maplibre-gl.css'
import { cityByFeedId, MAP_STYLE_URL } from './cities'
import replay from './helsinkiEtaReplay.json'

const clock = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Europe/Helsinki',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
})
const replayDate = new Intl.DateTimeFormat('en-GB', {
  timeZone: 'Europe/Helsinki',
  dateStyle: 'medium',
}).format(replay.decisionAt)
const forecasts = [
  { label: 'Transit Pulse', time: replay.modelArrival, detail: replay.modelVersion },
  { label: 'Schedule + delay', time: replay.scheduleAndDelayArrival },
  { label: 'HSL Trip Updates', time: replay.officialArrival, detail: `Received ${clock.format(replay.officialReceivedAt)}` },
]

/** Shows the recorded next-stop forecasts for one archived vehicle. */
export function EtaReplayMap() {
  const [selected, setSelected] = useState(false)
  const [arrived, setArrived] = useState(false)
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
            aria-label={`Show route ${replay.route} vehicle forecast`}
            aria-pressed={selected}
            onClick={() => setSelected(true)}
          >
            {replay.route}
          </button>
        </Marker>
      </Map>

      <header className="map-chrome">
        <h1 className="brand">ETA replay</h1>
        <p className="tagline">Helsinki · {replayDate}</p>
        <p className="tagline" aria-live="polite">{clock.format(replayTime)} Helsinki time</p>
        <div className="city-switcher">
          <a className="city-switcher-btn" href="?">Live map</a>
          <button className="city-switcher-btn" type="button" onClick={() => setSelected(true)}>
            Route {replay.route}
          </button>
        </div>
      </header>

      {selected && (
        <aside className="side-panel" aria-label="Vehicle forecast">
          <header className="side-panel-header">
            <div>
              <p className="side-panel-kicker">Route {replay.route} · vehicle {replay.vehicleId}</p>
              <h2 className="side-panel-title">{replay.stop.name}</h2>
              <p className="side-panel-meta">Next stop · forecast at {clock.format(replay.decisionAt)}</p>
            </div>
            <button type="button" className="side-panel-close" aria-label="Close forecast"
              onClick={() => setSelected(false)}>×</button>
          </header>
          <dl className="event-list">
            {forecasts.map(({ label, time, detail }) => (
              <div className="event-row" key={label}>
                <dt>{label}{detail && <span className="side-panel-meta"> · {detail}</span>}</dt>
                <dd className="forecast-time">
                  {clock.format(time)}
                  {arrived && <span> · {Math.round(Math.abs(time - replay.observedAt) / 1000)} s absolute error</span>}
                </dd>
              </div>
            ))}
            {arrived && (
              <div className="event-row" role="status">
                <dt>Observed arrival · Transit Pulse Processor</dt>
                <dd className="forecast-time">{clock.format(replay.observedAt)}</dd>
              </div>
            )}
          </dl>
          <button className="city-switcher-btn" type="button" onClick={() => setArrived(!arrived)}>
            {arrived ? 'Back to forecast' : 'Advance to observed arrival'}
          </button>
          <a className="city-switcher-btn" href="https://github.com/starmucks/transit-pulse/blob/v0.6/docs/stages/stage-6.md#published-helsinki-holdout-results">
            Held-out evaluation
          </a>
        </aside>
      )}
      <footer className="map-attribution">{cityByFeedId('hsl').attribution}</footer>
    </div>
  )
}
