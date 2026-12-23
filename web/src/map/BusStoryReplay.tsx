import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import Map, { Layer, NavigationControl, Source, type MapRef } from 'react-map-gl/maplibre'
import 'maplibre-gl/dist/maplibre-gl.css'
import { formatDelay } from '../api/format'
import { LanguageSwitcher } from '../i18n/LanguageSwitcher'
import { useLocale } from '../i18n/LocaleContext'
import { localeTag } from '../i18n/messages'
import type { Locale } from '../i18n/types'
import { cityByFeedId, MAP_STYLE_URL } from './cities'
import {
  clampStorySpeed,
  filterStoryEvents,
  nextStopAt,
  positionAt,
  stepClock,
  storyStepTimes,
  STORY_PLAYBACK_SPEEDS,
  visibleEvents,
  type StoryEventKind,
  type StoryPlaybackSpeed,
} from './busStoryPlayback'
import { DEFAULT_STORY_ID, REPLAY_STORIES, storyById, storyIdFromSearch, type ReplayStory } from './replayStories'
import { ensureVehicleModeIcons, modeIconId } from './vehicleModeIcons'

const SHAPE_SOURCE_ID = 'story-shape'
const STOP_SOURCE_ID = 'story-stops'
const NEXT_STOP_SOURCE_ID = 'story-next-stop'
const VEHICLE_SOURCE_ID = 'story-vehicle'

const JOURNAL_KINDS: readonly StoryEventKind[] = [
  'status',
  'see',
  'schedule',
  'forecast',
  'arrival',
  'compare',
]

function storyClock(ms: number, locale: Locale, timeZone: string): string {
  return new Date(ms).toLocaleTimeString(localeTag(locale), {
    timeZone,
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
  })
}

function writeStoryToUrl(storyId: string): void {
  const url = new URL(window.location.href)
  url.searchParams.set('replay', 'eta')
  if (storyId === DEFAULT_STORY_ID) {
    url.searchParams.delete('story')
  } else {
    url.searchParams.set('story', storyId)
  }
  window.history.replaceState(null, '', `${url.pathname}${url.search}${url.hash}`)
}

/** Shows one archived trip with a player and a journal. The player starts paused. */
export function BusStoryReplay() {
  const { locale, t } = useLocale()
  const mapRef = useRef<MapRef>(null)
  const journalRef = useRef<HTMLElement>(null)
  const [storyId, setStoryId] = useState(() => storyIdFromSearch(window.location.search))
  const story = storyById(storyId)
  const clockRef = useRef(story.startMs)
  const [clockMs, setClockMs] = useState(story.startMs)
  const [playing, setPlaying] = useState(false)
  const [speed, setSpeed] = useState<StoryPlaybackSpeed>(() => clampStorySpeed(story.playbackSpeed))
  const [enabledKinds, setEnabledKinds] = useState<ReadonlySet<StoryEventKind>>(
    () => new Set(JOURNAL_KINDS),
  )
  const speedRef = useRef(speed)
  const steps = useMemo(
    () => storyStepTimes(story.startMs, story.endMs, story.events),
    [story],
  )
  const position = positionAt(story.positions, clockMs)
  const nextStop = nextStopAt(story.nextStops, clockMs)
  const journal = visibleEvents(story.events, clockMs)
  const filteredJournal = filterStoryEvents(journal, enabledKinds)
  const journalNewestFirst = [...filteredJournal].reverse()
  const finished = clockMs >= story.endMs
  const atStart = clockMs <= story.startMs
  const newestAtMs = journal.at(-1)?.atMs
  const city = cityByFeedId(story.feedId)

  const shapeGeoJson = useMemo(
    () => ({
      type: 'FeatureCollection' as const,
      features: [
        {
          type: 'Feature' as const,
          properties: {},
          geometry: { type: 'LineString' as const, coordinates: story.shape },
        },
      ],
    }),
    [story],
  )
  const stopGeoJson = useMemo(
    () => ({
      type: 'FeatureCollection' as const,
      features: story.stops.map((stop) => ({
        type: 'Feature' as const,
        properties: { stopId: stop.stopId, name: stop.name },
        geometry: { type: 'Point' as const, coordinates: [stop.lon, stop.lat] },
      })),
    }),
    [story],
  )
  const nextStopGeoJson = useMemo(() => {
    const stop = story.stops.find((item) => item.stopId === nextStop?.stopId)
    return {
      type: 'FeatureCollection' as const,
      features: stop
        ? [
            {
              type: 'Feature' as const,
              properties: { stopId: stop.stopId, name: stop.name },
              geometry: { type: 'Point' as const, coordinates: [stop.lon, stop.lat] },
            },
          ]
        : [],
    }
  }, [nextStop?.stopId, story])
  const vehicleGeoJson = useMemo(
    () => ({
      type: 'FeatureCollection' as const,
      features: [
        {
          type: 'Feature' as const,
          properties: {
            mode: story.mode,
            delaySec: position.delaySec,
            selected: true,
            vehicleId: story.vehicleId,
          },
          geometry: { type: 'Point' as const, coordinates: [position.lon, position.lat] },
        },
      ],
    }),
    [position.delaySec, position.lat, position.lon, story.mode, story.vehicleId],
  )

  const followVehicle = useCallback(() => {
    const map = mapRef.current
    if (!map) {
      return
    }
    map.easeTo({
      center: [position.lon, position.lat],
      duration: 0,
      padding: { top: 80, bottom: 40, left: 280, right: 340 },
    })
  }, [position.lat, position.lon])

  useEffect(() => {
    followVehicle()
  }, [followVehicle])

  useEffect(() => {
    if (journalRef.current) {
      journalRef.current.scrollTop = 0
    }
  }, [filteredJournal.length, story.storyId])

  useEffect(() => {
    if (!playing) {
      return
    }
    let frame = 0
    let previous = performance.now()
    const tick = (now: number) => {
      const elapsed = now - previous
      previous = now
      const next = Math.min(story.endMs, clockRef.current + elapsed * speedRef.current)
      clockRef.current = next
      setClockMs(next)
      if (next >= story.endMs) {
        setPlaying(false)
        return
      }
      frame = requestAnimationFrame(tick)
    }
    frame = requestAnimationFrame(tick)
    return () => cancelAnimationFrame(frame)
  }, [playing, story.endMs])

  const onLoad = useCallback(() => {
    const map = mapRef.current
    if (!map) {
      return
    }
    void ensureVehicleModeIcons(map.getMap())
    const lons = story.positions.map((item) => item.lon)
    const lats = story.positions.map((item) => item.lat)
    map.fitBounds(
      [
        [Math.min(...lons), Math.min(...lats)],
        [Math.max(...lons), Math.max(...lats)],
      ],
      { padding: { top: 80, bottom: 48, left: 280, right: 340 }, duration: 0 },
    )
  }, [story])

  const selectStory = (next: ReplayStory) => {
    setPlaying(false)
    setStoryId(next.storyId)
    clockRef.current = next.startMs
    setClockMs(next.startMs)
    writeStoryToUrl(next.storyId)
  }

  const togglePlay = () => {
    if (finished) {
      clockRef.current = story.startMs
      setClockMs(story.startMs)
      setPlaying(true)
      return
    }
    setPlaying((current) => !current)
  }

  const step = (direction: -1 | 1) => {
    setPlaying(false)
    setClockMs((current) => {
      const next = stepClock(steps, current, direction)
      clockRef.current = next
      return next
    })
  }

  return (
    <div className="live-map">
      <Map
        key={story.storyId}
        ref={mapRef}
        initialViewState={{
          longitude: story.positions[0].lon,
          latitude: story.positions[0].lat,
          zoom: 14.2,
        }}
        mapStyle={MAP_STYLE_URL}
        attributionControl={false}
        onLoad={onLoad}
        style={{ width: '100%', height: '100%' }}
      >
        <NavigationControl position="bottom-right" showCompass={false} />
        <Source id={SHAPE_SOURCE_ID} type="geojson" data={shapeGeoJson}>
          <Layer
            id="story-shape-line"
            type="line"
            paint={{
              'line-color': '#0f7a6e',
              'line-width': 3.5,
              'line-opacity': 0.55,
            }}
          />
        </Source>
        <Source id={STOP_SOURCE_ID} type="geojson" data={stopGeoJson}>
          <Layer
            id="story-stops-circle"
            type="circle"
            paint={{
              'circle-radius': ['interpolate', ['linear'], ['zoom'], 10, 3.4, 16, 6.5],
              'circle-color': '#0f7a6e',
              'circle-stroke-width': 1.6,
              'circle-stroke-color': '#f3efe6',
              'circle-opacity': 0.92,
            }}
          />
        </Source>
        {nextStopGeoJson.features.length > 0 ? (
          <Source id={NEXT_STOP_SOURCE_ID} type="geojson" data={nextStopGeoJson}>
            <Layer
              id="story-next-stop-circle"
              type="circle"
              paint={{
                'circle-radius': ['interpolate', ['linear'], ['zoom'], 11, 7, 16, 11],
                'circle-color': '#f0b429',
                'circle-stroke-width': 2.4,
                'circle-stroke-color': '#10242b',
                'circle-opacity': 0.95,
              }}
            />
          </Source>
        ) : null}
        <Source id={VEHICLE_SOURCE_ID} type="geojson" data={vehicleGeoJson}>
          <Layer
            id="story-vehicle-halo"
            type="circle"
            paint={{
              'circle-radius': ['interpolate', ['linear'], ['zoom'], 11, 13, 14, 17, 16, 21],
              'circle-color': '#f0b429',
              'circle-opacity': 0.35,
              'circle-stroke-width': 2.4,
              'circle-stroke-color': '#10242b',
            }}
          />
          <Layer
            id="story-vehicle-icon"
            type="symbol"
            layout={{
              'icon-image': modeIconId(story.mode),
              'icon-size': ['interpolate', ['linear'], ['zoom'], 11, 0.55, 14, 0.75, 16, 0.92],
              'icon-allow-overlap': true,
              'icon-ignore-placement': true,
              'text-field': ['get', 'vehicleId'],
              'text-size': 12,
              'text-offset': [0, 1.4],
              'text-allow-overlap': true,
            }}
            paint={{
              'icon-color': [
                'case',
                ['>', ['coalesce', ['get', 'delaySec'], 0], 180],
                '#b33b5a',
                ['>', ['coalesce', ['get', 'delaySec'], 0], 60],
                '#c98a1a',
                '#0f7a6e',
              ],
              'icon-halo-color': '#f0b429',
              'icon-halo-width': 2.2,
              'icon-opacity': 0.95,
              'text-color': '#10242b',
              'text-halo-color': '#f3efe6',
              'text-halo-width': 1.2,
            }}
          />
        </Source>
      </Map>

      <header className="map-chrome story-chrome">
        <div className="chrome-head">
          <h1 className="brand">{t('eta.title')}</h1>
          <LanguageSwitcher />
        </div>
        <p className="tagline">
          {t(story.feedId === 'mbta' ? 'city.mbta' : 'city.hsl')} · {t('vehicle.route', { id: story.routeShortName })} · {story.vehicleId}
        </p>
        <label className="story-picker">
          <span className="chrome-kicker">{t('eta.stories')}</span>
          <select
            value={story.storyId}
            onChange={(event) => selectStory(storyById(event.target.value))}
          >
            {REPLAY_STORIES.map((item) => (
              <option key={item.storyId} value={item.storyId}>
                {locale === 'ru' ? item.labelRu : item.labelEn}
              </option>
            ))}
          </select>
        </label>
        <a className="chrome-action story-back" href="?">{t('eta.back')}</a>
      </header>

      <aside className="story-player" aria-label={t('eta.player')}>
        <p className="story-clock" aria-live="polite">
          {storyClock(clockMs, locale, story.timeZone)}
        </p>
        <p className="side-panel-meta">
          {t('vehicle.nextStop')}: {nextStop?.name ?? '—'}
        </p>
        <p className="side-panel-meta">{formatDelay(position.delaySec, locale)}</p>
        <div className="story-speeds" role="group" aria-label={t('eta.speed', { speed })}>
          {STORY_PLAYBACK_SPEEDS.map((option) => (
            <button
              key={option}
              type="button"
              className={option === speed ? 'story-speed is-selected' : 'story-speed'}
              aria-pressed={option === speed}
              onClick={() => {
                speedRef.current = option
                setSpeed(option)
              }}
            >
              ×{option}
            </button>
          ))}
        </div>
        <div className="story-controls">
          <button
            className="story-control"
            type="button"
            aria-label={t('eta.stepBack')}
            disabled={atStart}
            onClick={() => step(-1)}
          >
            <PlayerIcon kind="back" />
          </button>
          <button
            className="story-control story-control-main"
            type="button"
            aria-label={playing ? t('eta.pause') : t('eta.play')}
            onClick={togglePlay}
          >
            <PlayerIcon kind={playing ? 'pause' : 'play'} />
          </button>
          <button
            className="story-control"
            type="button"
            aria-label={t('eta.stepForward')}
            disabled={finished}
            onClick={() => step(1)}
          >
            <PlayerIcon kind="forward" />
          </button>
        </div>
        {finished ? <p className="side-panel-meta">{t('eta.complete')}</p> : null}
      </aside>

      <aside className="story-journal" aria-label={t('eta.journal')} ref={journalRef}>
        <p className="side-panel-kicker">{t('eta.journal')}</p>
        <div className="story-legend" role="group" aria-label={t('eta.journalFilters')}>
          {JOURNAL_KINDS.map((kind) => {
            const selected = enabledKinds.has(kind)
            return (
              <button
                type="button"
                className={
                  selected
                    ? `story-legend-item story-kind-${kind} is-on`
                    : `story-legend-item story-kind-${kind} is-off`
                }
                aria-pressed={selected}
                key={kind}
                onClick={() => {
                  setEnabledKinds((current) => {
                    const next = new Set(current)
                    if (next.has(kind)) {
                      next.delete(kind)
                    } else {
                      next.add(kind)
                    }
                    return next
                  })
                }}
              >
                {t(`eta.kind.${kind}`)}
              </button>
            )
          })}
        </div>
        {journal.length === 0 ? (
          <p className="side-panel-meta">{t('eta.journalEmpty')}</p>
        ) : filteredJournal.length === 0 ? (
          <p className="side-panel-meta">{t('eta.journalFilteredEmpty')}</p>
        ) : (
          <ol className="story-event-list">
            {journalNewestFirst.map((event, index) => (
              <li
                className={
                  event.atMs === newestAtMs
                    ? `story-event story-kind-${event.kind} is-current`
                    : `story-event story-kind-${event.kind}`
                }
                key={`${event.atMs}-${filteredJournal.length - index}`}
              >
                <time dateTime={new Date(event.atMs).toISOString()}>
                  {storyClock(event.atMs, locale, story.timeZone)}
                  <span>{t(`eta.kind.${event.kind}`)}</span>
                </time>
                <p>{locale === 'ru' ? event.ru : event.en}</p>
              </li>
            ))}
          </ol>
        )}
      </aside>

      <footer className="map-attribution">{city.attribution}</footer>
    </div>
  )
}

function PlayerIcon({ kind }: { kind: 'back' | 'play' | 'pause' | 'forward' }) {
  if (kind === 'play') {
    return (
      <svg viewBox="0 0 24 24" aria-hidden="true">
        <path d="M9 6.4c0-.7.8-1.1 1.4-.7l8.1 5.1c.6.4.6 1.2 0 1.6l-8.1 5.1c-.6.4-1.4 0-1.4-.7z" fill="currentColor" />
      </svg>
    )
  }
  if (kind === 'pause') {
    return (
      <svg viewBox="0 0 24 24" aria-hidden="true">
        <rect x="7" y="5.5" width="3.4" height="13" rx="1.2" fill="currentColor" />
        <rect x="13.6" y="5.5" width="3.4" height="13" rx="1.2" fill="currentColor" />
      </svg>
    )
  }
  if (kind === 'back') {
    return (
      <svg viewBox="0 0 24 24" aria-hidden="true">
        <rect x="6.2" y="6" width="2.2" height="12" rx="0.8" fill="currentColor" />
        <path d="M17.6 6.6c.7-.4 1.5.1 1.5.9v9c0 .8-.8 1.3-1.5.9l-7.2-4.5c-.6-.4-.6-1.3 0-1.7z" fill="currentColor" />
      </svg>
    )
  }
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true">
      <path d="M6.4 6.6c-.7-.4-1.5.1-1.5.9v9c0 .8.8 1.3 1.5.9l7.2-4.5c.6-.4.6-1.3 0-1.7z" fill="currentColor" />
      <rect x="15.6" y="6" width="2.2" height="12" rx="0.8" fill="currentColor" />
    </svg>
  )
}
