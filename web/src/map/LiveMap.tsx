import { useQuery } from '@tanstack/react-query'
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import Map, {
  Layer,
  NavigationControl,
  Source,
  type MapLayerMouseEvent,
  type MapRef,
  type ViewStateChangeEvent,
} from 'react-map-gl/maplibre'
import 'maplibre-gl/dist/maplibre-gl.css'
import { fetchRoutes, fetchRouteShapes, fetchRouteStops, fetchStops } from '../api/catalogue'
import {
  fetchDemoSource,
  requestDemoSource,
  stopEventsSinceForDemo,
  type DemoSourceState,
} from '../api/demoSource'
import { formatClockWithUtcOffset } from '../api/format'
import { fetchIncidents, fetchMapVehicle } from '../api/realtime'
import type { IncidentDto, StopDto } from '../api/types'
import { isLatencyBenchEnabled, useLatencyBench } from '../perf/useLatencyBench'
import { createCadenceProbe } from '../perf/markerCadence'
import { LanguageSwitcher } from '../i18n/LanguageSwitcher'
import { useLocale } from '../i18n/LocaleContext'
import type { MessageKey } from '../i18n/messages'
import { CitySnapshotPanel } from '../panels/CitySnapshotPanel'
import { IncidentPanel } from '../panels/IncidentPanel'
import { RoutePanel } from '../panels/RoutePanel'
import { StopPanel } from '../panels/StopPanel'
import { vehiclesNearStop } from '../panels/vehiclesNearStop'
import { VehiclePanel } from '../panels/VehiclePanel'
import { CITIES, cityByFeedId, DEFAULT_FEED_ID, MAP_STYLE_URL } from './cities'
import { countVehiclesInView } from './countVehiclesInView'
import { DELAY_BANDS, type DelayBand } from './delayBand'
import { filterVehiclesByDelay } from './filterVehiclesByDelay'
import { filterVehiclesByMode } from './filterVehiclesByMode'
import { filterVehiclesByRoute } from './filterVehiclesByRoute'
import { latestFeedUpdateMs, secondsUntilNextUpdate } from './nextUpdateCountdown'
import { NO_CAMERA_PADDING, panelCameraPadding, type CameraPadding } from './panelCameraPadding'
import { modeForRoute, modesInCatalogue, VEHICLE_MODES, withoutOmittedModes, type VehicleMode } from './routeMode'
import { shapesToGeoJson } from './shapesToGeoJson'
import { stopsByIdToGeoJson, stopsToGeoJson } from './stopsToGeoJson'
import type { GeoBoundingBox, MapVehicle } from './types'
import { useSmoothVehicleGeoJson } from './useSmoothVehicleGeoJson'
import { useVehicleHub } from './useVehicleHub'
import { ensureVehicleModeIcons, modeGlyphSvg, modeIconId } from './vehicleModeIcons'

const VEHICLE_SOURCE_ID = 'vehicles'
const ICON_LAYER_ID = 'vehicles-icon'
const HIT_LAYER_ID = 'vehicles-hit'
const SELECTED_LAYER_ID = 'vehicles-selected'
const LABEL_LAYER_ID = 'vehicles-label'
const EMPTY_ROUTE_TYPES: ReadonlyMap<string, number> = new globalThis.Map()
const STOP_SOURCE_ID = 'stops'
const STOP_LAYER_ID = 'stops-circle'
const ROUTE_STOPS_SOURCE_ID = 'route-stops'
const ROUTE_STOPS_LAYER_ID = 'route-stops-circle'
const NEXT_STOP_SOURCE_ID = 'next-stop'
const NEXT_STOP_LAYER_ID = 'next-stop-circle'
const SHAPE_SOURCE_ID = 'route-shapes'
const SHAPE_LAYER_ID = 'route-shapes-line'
const INCIDENT_LAYER_ID = 'incidents-circle'
const NO_INCIDENTS: readonly IncidentDto[] = []
/** Close enough to read a stop or vehicle without jumping to street level. */
const FOCUS_ZOOM = 15
const FOCUS_DURATION_MS = 900

/** Matches icon-color thresholds in the vehicles layer. */
const DELAY_LEGEND: readonly { band: DelayBand; color: string; labelKey: MessageKey }[] = [
  { band: 'onTime', color: '#0f7a6e', labelKey: 'legend.onTime' },
  { band: 'delayed', color: '#c98a1a', labelKey: 'legend.delayed' },
  { band: 'late', color: '#b33b5a', labelKey: 'legend.late' },
]

type LiveMapProps = {
  feedId?: string
  onFeedChange?: (feedId: string) => void
}

type Selection =
  | { kind: 'stop'; stop: StopDto }
  | { kind: 'route'; routeId: string }
  | { kind: 'vehicle'; vehicleId: string }
  | { kind: 'incidents'; incidentKey?: string }

/**
 * Full-bleed live map: city switcher, viewport-following SignalR subscription,
 * stop click → arrivals panel, vehicle click → vehicle forecast and route link.
 */
export function LiveMap({
  feedId = DEFAULT_FEED_ID,
  onFeedChange,
}: LiveMapProps) {
  const { locale, t } = useLocale()
  const city = cityByFeedId(feedId)
  const mapRef = useRef<MapRef>(null)
  // Pin the first paint only — later city picks fly the camera; a changing initialViewState can snap.
  const initialViewState = useRef(cityByFeedId(feedId).center).current
  const focusedIncidentKey = useRef<string | null>(null)
  const focusedSelection = useRef<string | null>(null)
  const cameraPadded = useRef(false)
  const vehicleLookup = useRef(0)
  const [pinnedVehicle, setPinnedVehicle] = useState<MapVehicle | null>(null)
  const [vehicleLookupState, setVehicleLookupState] = useState<'idle' | 'loading' | 'missing'>('idle')
  const [viewport, setViewport] = useState<GeoBoundingBox | null>(() => cityByFeedId(feedId).viewport)
  const [selection, setSelection] = useState<Selection | null>(null)
  const routeId = selection?.kind === 'route' ? selection.routeId : null
  const benchEnabled = isLatencyBenchEnabled()
  const { stats: latencyStats, noteSample } = useLatencyBench(benchEnabled)
  const refreshSec = city.pollSec
  const [clockTick, setClockTick] = useState(0)

  const { vehicles: hubVehicles, status, subscribing, error, sync } = useVehicleHub({
    feedId: city.feedId,
    viewport,
    onAcceptedDelta: noteSample,
  })
  const routesQuery = useQuery({
    queryKey: ['routes', city.feedId],
    queryFn: ({ signal }) => fetchRoutes(city.feedId, signal),
    staleTime: 10 * 60_000,
  })
  const routeTypeById = useMemo(() => {
    const byId = new globalThis.Map<string, number>()
    for (const route of routesQuery.data ?? []) {
      byId.set(route.routeId, route.routeType)
    }
    return byId.size > 0 ? byId : EMPTY_ROUTE_TYPES
  }, [routesQuery.data])
  const routeShortNameById = useMemo(() => {
    const byId = new globalThis.Map<string, string>()
    for (const route of routesQuery.data ?? []) {
      if (route.shortName) {
        byId.set(route.routeId, route.shortName)
      }
    }
    return byId
  }, [routesQuery.data])
  const cityModes = useMemo(() => modesInCatalogue(routeTypeById), [routeTypeById])
  const [enabledModes, setEnabledModes] = useState<ReadonlySet<VehicleMode>>(
    () => new Set(VEHICLE_MODES),
  )
  const [enabledDelays, setEnabledDelays] = useState<ReadonlySet<DelayBand>>(
    () => new Set(DELAY_BANDS),
  )

  useEffect(() => {
    setEnabledModes(new Set(VEHICLE_MODES))
    setEnabledDelays(new Set(DELAY_BANDS))
  }, [city.feedId])

  // Route selection filters the viewport stream for markers; full-route count lives in RoutePanel.
  const routeVehicles = useMemo(
    () => filterVehiclesByRoute(hubVehicles, routeId),
    [hubVehicles, routeId],
  )
  const vehicles = useMemo(() => {
    const remaining = withoutOmittedModes(routeVehicles, routeTypeById)
    const byMode =
      routeTypeById.size === 0
        ? remaining
        : filterVehiclesByMode(remaining, enabledModes, routeTypeById)
    return filterVehiclesByDelay(byMode, enabledDelays)
  }, [routeVehicles, enabledModes, enabledDelays, routeTypeById])

  useEffect(() => {
    const tick = window.setInterval(() => setClockTick((n) => n + 1), 1_000)
    return () => window.clearInterval(tick)
  }, [])
  const serverNowMs =
    sync && clockTick >= 0
      ? sync.sentAtMs + Math.max(0, Date.now() - sync.receivedAtMs)
      : null
  const selectedVehicle = selection?.kind === 'vehicle'
    ? hubVehicles.get(selection.vehicleId)
      ?? (pinnedVehicle?.vehicleId === selection.vehicleId ? pinnedVehicle : undefined)
    : undefined
  const vehiclesOnMap = useMemo(
    () => countVehiclesInView(vehicles.values(), viewport),
    [vehicles, viewport],
  )
  const lastFeedUpdateMs = useMemo(
    () => latestFeedUpdateMs(hubVehicles.values()),
    [hubVehicles],
  )
  const showNextUpdate = city.feedId !== 'hsl'
  const countdownNowMs = serverNowMs ?? Date.now()
  const nextUpdateSec =
    lastFeedUpdateMs === null
      ? null
      : secondsUntilNextUpdate(lastFeedUpdateMs, countdownNowMs, refreshSec)
  const nearbyAtStop = useMemo(() => {
    if (selection?.kind !== 'stop') return []
    return vehiclesNearStop(withoutOmittedModes(hubVehicles, routeTypeById).values(), selection.stop)
  }, [selection, hubVehicles, routeTypeById])

  const stopsQuery = useQuery({
    queryKey: ['stops', city.feedId],
    queryFn: ({ signal }) => fetchStops(city.feedId, signal),
    staleTime: 10 * 60_000,
  })

  const shapesQuery = useQuery({
    queryKey: ['route-shapes', city.feedId, routeId],
    queryFn: ({ signal }) => fetchRouteShapes(city.feedId, routeId!, signal),
    enabled: routeId !== null,
    staleTime: 10 * 60_000,
  })
  const routeStopsQuery = useQuery({
    queryKey: ['route-stops', city.feedId, routeId],
    queryFn: ({ signal }) => fetchRouteStops(city.feedId, routeId!, signal),
    enabled: routeId !== null,
    staleTime: 10 * 60_000,
  })

  const incidentsQuery = useQuery({
    queryKey: ['incidents', city.feedId],
    queryFn: ({ signal }) => fetchIncidents(city.feedId, signal),
    refetchInterval: 30_000,
  })

  const demoSourceQuery = useQuery({
    queryKey: ['demo-source'],
    queryFn: ({ signal }) => fetchDemoSource(signal),
    refetchInterval: (query) => {
      const status = query.state.data?.status
      return status === 'switching' ? 500 : 2_000
    },
    retry: false,
  })
  const demoSource = demoSourceQuery.data
  const demoSwitchEnabled = demoSource !== null && demoSource !== undefined
  const demoSwitching = demoSource?.status === 'switching'
  const [demoSwitchError, setDemoSwitchError] = useState<string | null>(null)

  const onDemoSource = useCallback(async (mode: 'live' | 'replay') => {
    setDemoSwitchError(null)
    try {
      const next = await requestDemoSource(mode)
      await demoSourceQuery.refetch()
      return next
    } catch (error) {
      setDemoSwitchError(error instanceof Error ? error.message : t('source.switchFailed'))
      return null
    }
  }, [demoSourceQuery, t])
  const incidents = incidentsQuery.data ?? NO_INCIDENTS
  const selectedIncidentKey = selection?.kind === 'incidents' ? selection.incidentKey : undefined
  const selectedIncident = useMemo(
    () => selectedIncidentKey === undefined
      ? undefined
      : incidents.find((incident) => incidentKey(incident) === selectedIncidentKey),
    [incidents, selectedIncidentKey],
  )

  useLayoutEffect(() => {
    const map = mapRef.current
    if (!map) {
      return
    }
    if (!selectedIncident || !selectedIncidentKey) {
      focusedIncidentKey.current = null
      return
    }
    if (focusedIncidentKey.current === selectedIncidentKey) {
      return
    }
    focusedIncidentKey.current = selectedIncidentKey

    const rendered = renderedIncidentPoint(map, selectedIncidentKey)
    cameraPadded.current = true
    map.easeTo({
      center: rendered ?? [selectedIncident.lon, selectedIncident.lat],
      zoom: Math.max(map.getZoom(), FOCUS_ZOOM),
      duration: FOCUS_DURATION_MS,
      padding: sidePanelPadding(map),
      essential: true,
    })
  }, [selectedIncident, selectedIncidentKey])

  useLayoutEffect(() => {
    const map = mapRef.current
    if (!map) {
      return
    }

    let key: string | null = null
    let lon: number | undefined
    let lat: number | undefined
    if (selection?.kind === 'stop') {
      key = `stop:${selection.stop.stopId}`
      lon = selection.stop.lon
      lat = selection.stop.lat
    } else if (selection?.kind === 'vehicle' && selectedVehicle) {
      key = `vehicle:${selectedVehicle.vehicleId}`
      lon = selectedVehicle.lon
      lat = selectedVehicle.lat
    } else if (selection?.kind !== 'vehicle') {
      focusedSelection.current = null
      if (!selection && cameraPadded.current) {
        cameraPadded.current = false
        map.easeTo({ padding: NO_CAMERA_PADDING, duration: FOCUS_DURATION_MS, essential: true })
      }
      return
    }

    if (!key || lon === undefined || lat === undefined || focusedSelection.current === key) {
      return
    }
    focusedSelection.current = key

    const rendered = renderedSelectionPoint(map, selection)
    cameraPadded.current = true
    map.easeTo({
      center: rendered ?? [lon, lat],
      zoom: Math.max(map.getZoom(), FOCUS_ZOOM),
      duration: FOCUS_DURATION_MS,
      padding: sidePanelPadding(map),
      essential: true,
    })
  }, [selection, selectedVehicle])

  /** Switch city from the chrome control: reset UI, Subscribe bbox, and camera together. */
  const selectCity = useCallback(
    (nextFeedId: string) => {
      if (nextFeedId === city.feedId) {
        return
      }
      const next = cityByFeedId(nextFeedId)
      setSelection(null)
      setPinnedVehicle(null)
      setVehicleLookupState('idle')
      setViewport(next.viewport)
      // speed+curve (no fixed duration): short hops stay snappy, ocean crossings arc and take longer.
      mapRef.current?.flyTo({
        center: [next.center.longitude, next.center.latitude],
        zoom: next.center.zoom,
        speed: 0.7,
        curve: 1.7,
        essential: true,
      })
      onFeedChange?.(next.feedId)
    },
    [city.feedId, onFeedChange],
  )

  const stopById = useMemo(() => {
    const byId = new globalThis.Map<string, StopDto>()
    for (const stop of stopsQuery.data ?? []) {
      byId.set(stop.stopId, stop)
    }
    return byId
  }, [stopsQuery.data])

  const cadence = benchEnabled && new URLSearchParams(window.location.search).get('cadence') === '1'
  const onRender = useMemo(
    () => cadence ? createCadenceProbe(ICON_LAYER_ID) : undefined,
    [cadence],
  )
  // Paint glides between SignalR fixes; panels still use authoritative `vehicles`.
  const paintedVehicles = useMemo(() => {
    if (!selectedVehicle || vehicles.has(selectedVehicle.vehicleId)) {
      return vehicles
    }
    const next = new globalThis.Map(vehicles)
    next.set(selectedVehicle.vehicleId, selectedVehicle)
    return next
  }, [vehicles, selectedVehicle])
  const vehicleGeoJson = useSmoothVehicleGeoJson(paintedVehicles, city.feedId, cadence, routeTypeById)
  const selectedVehicleId = selection?.kind === 'vehicle' ? selection.vehicleId : null
  const paintedVehicleGeoJson = useMemo(
    () => markSelectedVehicle(vehicleGeoJson, selectedVehicleId),
    [vehicleGeoJson, selectedVehicleId],
  )
  const stopGeoJson = useMemo(() => stopsToGeoJson(stopsQuery.data ?? []), [stopsQuery.data])
  const routeStopsGeoJson = useMemo(
    () => stopsByIdToGeoJson(routeStopsQuery.data ?? [], stopById),
    [routeStopsQuery.data, stopById],
  )
  const highlightStopId =
    selection?.kind === 'stop' ? selection.stop.stopId : (selectedVehicle?.nextStopId ?? null)
  const highlightStops = useMemo(() => {
    if (selection?.kind === 'stop' && !stopById.has(selection.stop.stopId)) {
      return new globalThis.Map(stopById).set(selection.stop.stopId, selection.stop)
    }
    return stopById
  }, [selection, stopById])
  const nextStopGeoJson = useMemo(
    () => stopsByIdToGeoJson(highlightStopId ? [highlightStopId] : [], highlightStops),
    [highlightStopId, highlightStops],
  )
  const incidentGeoJson = useMemo(() => ({
    type: 'FeatureCollection' as const,
    features: incidents.map((incident) => ({
      type: 'Feature' as const,
      properties: { key: incidentKey(incident), status: incident.status },
      geometry: { type: 'Point' as const, coordinates: [incident.lon, incident.lat] },
    })),
  }), [incidents])
  const shapeGeoJson = useMemo(
    () => shapesToGeoJson(shapesQuery.data ?? []),
    [shapesQuery.data],
  )

  const onLoad = useCallback(() => {
    const map = mapRef.current
    if (!map) {
      return
    }
    setViewport(boundsFromMap(map))
    void ensureVehicleModeIcons(map.getMap())
  }, [])

  const onMoveEnd = useCallback((event: ViewStateChangeEvent) => {
    setViewport(boundsFromMap(event.target))
  }, [])

  const openRoute = useCallback((nextRouteId: string) => {
    setSelection({ kind: 'route', routeId: nextRouteId })
  }, [])

  const openVehicle = useCallback((vehicleId: string) => {
    const request = ++vehicleLookup.current
    setVehicleLookupState('idle')
    const local = hubVehicles.get(vehicleId)
    if (local) {
      setPinnedVehicle(null)
      setSelection({ kind: 'vehicle', vehicleId })
      return
    }

    setPinnedVehicle(null)
    setSelection({ kind: 'vehicle', vehicleId })
    setVehicleLookupState('loading')
    void fetchMapVehicle(city.feedId, vehicleId)
      .then((remote) => {
        if (vehicleLookup.current !== request) {
          return
        }
        if (!remote) {
          setVehicleLookupState('missing')
          return
        }
        setPinnedVehicle(remote)
        setVehicleLookupState('idle')
      })
      .catch(() => {
        if (vehicleLookup.current === request) {
          setVehicleLookupState('missing')
        }
      })
  }, [city.feedId, hubVehicles])

  function locateIncident(incident: IncidentDto) {
    setSelection({ kind: 'incidents', incidentKey: incidentKey(incident) })
  }

  const onClick = useCallback(
    (event: MapLayerMouseEvent) => {
      const incidentHit = event.features?.find((feature) => feature.layer?.id === INCIDENT_LAYER_ID)
      const key = incidentHit?.properties?.key
      if (typeof key === 'string') {
        const incident = incidents.find((row) => incidentKey(row) === key)
        if (incident) {
          locateIncident(incident)
        } else {
          setSelection({ kind: 'incidents', incidentKey: key })
        }
        return
      }

      const vehicleHit = event.features?.find(
        (feature) => feature.layer?.id === HIT_LAYER_ID || feature.layer?.id === ICON_LAYER_ID,
      )
      const vehicleId = vehicleHit?.properties?.vehicleId
      if (typeof vehicleId === 'string') {
        openVehicle(vehicleId)
        return
      }

      const stopHit = event.features?.find((feature) => feature.layer?.id === STOP_LAYER_ID)
      if (stopHit) {
        const stopId = stopHit.properties?.stopId
        if (typeof stopId === 'string') {
          const stop = stopById.get(stopId)
          if (stop) {
            setSelection({ kind: 'stop', stop })
          }
        }
        return
      }

      setSelection(null)
    },
    [incidents, openVehicle, stopById],
  )

  const tagline =
    selection?.kind === 'route'
      ? t('tagline.route', { routeId: selection.routeId })
      : selection?.kind === 'stop'
        ? t('tagline.stop', { name: selection.stop.name ?? selection.stop.stopId })
        : null

  return (
    <div className="live-map">
      <Map
        ref={mapRef}
        initialViewState={initialViewState}
        mapStyle={MAP_STYLE_URL}
        attributionControl={false}
        interactiveLayerIds={[HIT_LAYER_ID, ICON_LAYER_ID, STOP_LAYER_ID, INCIDENT_LAYER_ID]}
        onLoad={onLoad}
        onRender={onRender}
        onMoveEnd={onMoveEnd}
        onClick={onClick}
        cursor="pointer"
        style={{ width: '100%', height: '100%' }}
      >
        <NavigationControl position="bottom-right" showCompass={false} />

        {routeId && shapeGeoJson.features.length > 0 ? (
          <Source id={SHAPE_SOURCE_ID} type="geojson" data={shapeGeoJson}>
            <Layer
              id={SHAPE_LAYER_ID}
              type="line"
              paint={{
                'line-color': '#0f7a6e',
                'line-width': 3.5,
                'line-opacity': 0.55,
              }}
            />
          </Source>
        ) : null}

        <Source id={STOP_SOURCE_ID} type="geojson" data={stopGeoJson}>
          <Layer
            id={STOP_LAYER_ID}
            type="circle"
            minzoom={13}
            paint={{
              'circle-radius': ['interpolate', ['linear'], ['zoom'], 13, 2.2, 16, 4.5],
              'circle-color': '#f3efe6',
              'circle-stroke-width': 1,
              'circle-stroke-color': '#4a6570',
              'circle-opacity': 0.9,
            }}
          />
        </Source>

        {routeId && routeStopsGeoJson.features.length > 0 ? (
          <Source id={ROUTE_STOPS_SOURCE_ID} type="geojson" data={routeStopsGeoJson}>
            <Layer
              id={ROUTE_STOPS_LAYER_ID}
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
        ) : null}

        {nextStopGeoJson.features.length > 0 ? (
          <Source id={NEXT_STOP_SOURCE_ID} type="geojson" data={nextStopGeoJson}>
            <Layer
              id={NEXT_STOP_LAYER_ID}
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

        <Source id={VEHICLE_SOURCE_ID} type="geojson" data={paintedVehicleGeoJson}>
          <Layer
            id={SELECTED_LAYER_ID}
            type="circle"
            filter={['==', ['get', 'selected'], true]}
            paint={{
              'circle-radius': ['interpolate', ['linear'], ['zoom'], 11, 13, 14, 17, 16, 21],
              'circle-color': '#f0b429',
              'circle-opacity': 0.35,
              'circle-stroke-width': 2.4,
              'circle-stroke-color': '#10242b',
            }}
          />
          <Layer
            id={HIT_LAYER_ID}
            type="circle"
            paint={{
              'circle-radius': ['interpolate', ['linear'], ['zoom'], 11, 8, 14, 11, 16, 13],
              'circle-color': '#10242b',
              'circle-opacity': 0,
              'circle-stroke-opacity': 0,
            }}
          />
          <Layer
            id={ICON_LAYER_ID}
            type="symbol"
            layout={{
              'icon-image': [
                'match',
                ['get', 'mode'],
                'tram',
                modeIconId('tram'),
                'metro',
                modeIconId('metro'),
                modeIconId('bus'),
              ],
              'icon-size': ['interpolate', ['linear'], ['zoom'], 11, 0.55, 14, 0.75, 16, 0.92],
              'icon-allow-overlap': true,
              'icon-ignore-placement': true,
              'icon-rotation-alignment': 'viewport',
              'icon-pitch-alignment': 'viewport',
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
              'icon-halo-color': [
                'case',
                ['==', ['get', 'selected'], true],
                '#f0b429',
                '#10242b',
              ],
              'icon-halo-width': ['case', ['==', ['get', 'selected'], true], 2.2, 1.1],
              'icon-opacity': 0.95,
            }}
          />
          <Layer
            id={LABEL_LAYER_ID}
            type="symbol"
            minzoom={14}
            layout={{
              'text-field': ['coalesce', ['get', 'vehicleId'], ''],
              'text-size': 10,
              'text-font': ['Noto Sans Bold', 'Arial Unicode MS Bold'],
              'text-offset': [0, 1.35],
              'text-anchor': 'top',
              'text-allow-overlap': false,
            }}
            paint={{
              'text-color': '#10242b',
              'text-halo-color': 'rgba(231, 238, 241, 0.92)',
              'text-halo-width': 1.2,
            }}
          />
        </Source>

        <Source id="incidents" type="geojson" data={incidentGeoJson}>
          <Layer
            id={INCIDENT_LAYER_ID}
            type="circle"
            paint={{
              'circle-radius': ['case', ['==', ['get', 'key'], selectedIncidentKey ?? ''], 13, 10],
              'circle-color': ['case', ['==', ['get', 'status'], 'confirmed'], '#6d28a3', '#f3efe6'],
              'circle-opacity': 0.75,
              'circle-stroke-width': 2.5,
              'circle-stroke-color': '#6d28a3',
            }}
          />
        </Source>
      </Map>

      <header className="map-chrome">
        <div className="brand-row">
          <p className="brand">Transit Pulse</p>
          <p className="chrome-sync" aria-live="polite">
            <span>
              {t('chrome.serverTime', {
                time: serverNowMs !== null ? formatClockWithUtcOffset(serverNowMs, locale) : '—',
              })}
            </span>
            {showNextUpdate ? (
              <span>
                {nextUpdateSec === null
                  ? t('chrome.nextUpdate', { sec: '—' })
                  : nextUpdateSec === 0
                    ? t('chrome.nextUpdateDue')
                    : t('chrome.nextUpdate', { sec: nextUpdateSec })}
              </span>
            ) : null}
            <span>{t('chrome.refreshEvery', { sec: refreshSec })}</span>
          </p>
        </div>
        <div className="city-switcher" role="group" aria-label={t('controls.map')}>
          {CITIES.map((option) => {
            const selected = option.feedId === city.feedId
            return (
              <button
                key={option.feedId}
                type="button"
                className={selected ? 'city-switcher-btn is-selected' : 'city-switcher-btn'}
                aria-pressed={selected}
                onClick={() => selectCity(option.feedId)}
              >
                {t(`city.${option.feedId}` as MessageKey)}
              </button>
            )
          })}
          <button
            type="button"
            className={selection?.kind === 'incidents' ? 'city-switcher-btn is-selected' : 'city-switcher-btn'}
            aria-pressed={selection?.kind === 'incidents'}
            onClick={() => setSelection(selection?.kind === 'incidents' ? null : { kind: 'incidents' })}
          >
            {t('btn.incidents')}
          </button>
          {demoSwitchEnabled ? (
            <span className="source-switcher" role="group" aria-label={t('controls.source')}>
              <button
                type="button"
                className={demoSourceSelected(demoSource, 'live') ? 'city-switcher-btn is-selected' : 'city-switcher-btn'}
                aria-pressed={demoSourceSelected(demoSource, 'live')}
                disabled={demoSwitching}
                onClick={() => void onDemoSource('live')}
              >
                {t('btn.live')}
              </button>
              <button
                type="button"
                className={demoSourceSelected(demoSource, 'replay') ? 'city-switcher-btn is-selected' : 'city-switcher-btn'}
                aria-pressed={demoSourceSelected(demoSource, 'replay')}
                disabled={demoSwitching}
                onClick={() => void onDemoSource('replay')}
              >
                {t('btn.replay')}
              </button>
            </span>
          ) : (
            <a className="city-switcher-btn" href="?replay=eta">{t('btn.etaReplay')}</a>
          )}
          <a className="city-switcher-btn" href="/status" target="_blank" rel="noopener">{t('btn.status')}</a>
          <LanguageSwitcher />
        </div>
        {tagline ? <p className="tagline">{tagline}</p> : null}
        <p className={`status status-${status}`} aria-live="polite">
          {statusLabel(
            t,
            status,
            subscribing,
            vehiclesOnMap,
            error,
            stopsQuery,
            routeId !== null,
          )}
          {demoSwitchEnabled ? ` · ${demoSourceLabel(t, demoSource)}` : ''}
          {demoSwitchError ? ` · ${demoSwitchError}` : ''}
        </p>
      </header>

      {selection?.kind === 'stop' ? (
        <StopPanel
          feedId={city.feedId}
          stop={selection.stop}
          nearbyVehicles={nearbyAtStop}
          eventsSince={stopEventsSinceForDemo(demoSource)}
          onClose={() => setSelection(null)}
          onOpenRoute={openRoute}
          onOpenVehicle={openVehicle}
        />
      ) : null}

      {selection?.kind === 'route' ? (
        <RoutePanel
          feedId={city.feedId}
          routeId={selection.routeId}
          onClose={() => setSelection(null)}
        />
      ) : null}

      {selectedVehicle ? (
        <VehiclePanel feedId={city.feedId} vehicle={selectedVehicle} stops={stopById}
          mode={modeForRoute(selectedVehicle.routeId, routeTypeById)}
          onClose={() => setSelection(null)} onOpenRoute={openRoute} />
      ) : null}

      {selection?.kind === 'incidents' ? (
        <IncidentPanel
          incidents={incidents}
          selected={selectedIncident}
          isPending={incidentsQuery.isPending}
          error={incidentsQuery.error}
          onSelect={locateIncident}
          onBack={() => setSelection({ kind: 'incidents' })}
          onClose={() => setSelection(null)}
          routeShortNameById={routeShortNameById}
        />
      ) : null}

      {selection?.kind === 'vehicle' && !selectedVehicle ? (
        <aside className="side-panel" aria-label={t('vehicle.lookingUp')}>
          <p className="side-panel-meta" role="status">
            {vehicleLookupState === 'missing' ? t('vehicle.missing') : t('vehicle.lookingUp')}
          </p>
        </aside>
      ) : null}

      {selection === null
        ? <CitySnapshotPanel feedId={city.feedId} nowMs={serverNowMs} refreshSec={refreshSec} /> : null}

      <aside className="map-legend" aria-label={t('legend.title')}>
        <p className="map-legend-title">{t('legend.title')}</p>
        <p className="map-legend-hint">{t('legend.hint')}</p>
        <p className="map-legend-title map-legend-section">{t('legend.delays')}</p>
        <ul className="map-legend-list" aria-label={t('legend.delays')}>
          {DELAY_LEGEND.map((item) => {
            const selected = enabledDelays.has(item.band)
            return (
              <li key={item.band}>
                <button
                  type="button"
                  className={selected ? 'map-legend-filter is-on' : 'map-legend-filter is-off'}
                  aria-pressed={selected}
                  onClick={() => setEnabledDelays((current) => toggleSetValue(current, item.band))}
                >
                  <span className="map-legend-check" aria-hidden />
                  <span className="map-legend-swatch" style={{ background: item.color }} aria-hidden />
                  <span>{t(item.labelKey)}</span>
                </button>
              </li>
            )
          })}
          <li className="map-legend-static">
            <span className="map-legend-swatch incident-swatch" aria-hidden />
            <span>{t('legend.incident')}</span>
          </li>
        </ul>
        {cityModes.length > 0 ? (
          <>
            <p className="map-legend-title map-legend-modes">{t('legend.modes')}</p>
            <ul className="map-legend-list" aria-label={t('controls.modes')}>
              {cityModes.map((mode) => {
                const selected = enabledModes.has(mode)
                return (
                  <li key={mode}>
                    <button
                      type="button"
                      className={selected ? 'map-legend-filter is-on' : 'map-legend-filter is-off'}
                      aria-pressed={selected}
                      onClick={() => setEnabledModes((current) => toggleSetValue(current, mode))}
                    >
                      <span className="map-legend-check" aria-hidden />
                      <ModeGlyph mode={mode} />
                      <span>{t(`mode.${mode}` as MessageKey)}</span>
                    </button>
                  </li>
                )
              })}
            </ul>
          </>
        ) : null}
      </aside>

      {benchEnabled ? (
        <aside className="latency-bench" aria-label={t('legend.latency')}>
          <p className="map-legend-title">{t('legend.latency')}</p>
          <p className="latency-bench-line">
            total n={latencyStats.total.count}
            {' · '}
            p50={formatLatencyMs(latencyStats.total.p50Ms)}
            {' · '}
            p95={formatLatencyMs(latencyStats.total.p95Ms)}
          </p>
          <p className="latency-bench-line">
            to Redis n={latencyStats.toRedis.count}
            {' · '}
            p50={formatLatencyMs(latencyStats.toRedis.p50Ms)}
            {' · '}
            p95={formatLatencyMs(latencyStats.toRedis.p95Ms)}
          </p>
          <p className="latency-bench-line">
            source age n={latencyStats.sourceAge.count}
            {' · '}
            p50={formatLatencyMs(latencyStats.sourceAge.p50Ms)}
            {' · '}
            p95={formatLatencyMs(latencyStats.sourceAge.p95Ms)}
          </p>
          <p className="latency-bench-line">
            ingest→Redis n={latencyStats.ingestToRedis.count}
            {' · '}
            p50={formatLatencyMs(latencyStats.ingestToRedis.p50Ms)}
            {' · '}
            p95={formatLatencyMs(latencyStats.ingestToRedis.p95Ms)}
          </p>
          <p className="latency-bench-line">
            Redis→send n={latencyStats.redisToSend.count}
            {' · '}
            p50={formatLatencyMs(latencyStats.redisToSend.p50Ms)}
            {' · '}
            p95={formatLatencyMs(latencyStats.redisToSend.p95Ms)}
          </p>
          <p className="latency-bench-line">
            send→browser n={latencyStats.sendToBrowser.count}
            {' · '}
            p50={formatLatencyMs(latencyStats.sendToBrowser.p50Ms)}
            {' · '}
            p95={formatLatencyMs(latencyStats.sendToBrowser.p95Ms)}
          </p>
        </aside>
      ) : null}

      <footer className="map-attribution">
        <span>{city.attribution}</span>
      </footer>
    </div>
  )
}

function toggleSetValue<T>(current: ReadonlySet<T>, value: T): Set<T> {
  const next = new Set(current)
  if (next.has(value)) {
    next.delete(value)
  } else {
    next.add(value)
  }
  return next
}

function ModeGlyph({ mode }: { mode: VehicleMode }) {
  return (
    <span
      className="mode-glyph"
      aria-hidden
      dangerouslySetInnerHTML={{ __html: modeGlyphSvg(mode) }}
    />
  )
}

function demoSourceSelected(state: DemoSourceState | null | undefined, mode: 'live' | 'replay'): boolean {
  if (!state) {
    return false
  }
  if (state.status === 'replay-complete') {
    return mode === 'replay'
  }
  if (state.status === 'switching') {
    return state.mode === mode
  }
  return state.status === mode || state.mode === mode
}

function demoSourceLabel(
  t: (key: MessageKey, vars?: Record<string, string | number>) => string,
  state: DemoSourceState | null | undefined,
): string {
  if (!state) {
    return ''
  }
  switch (state.status) {
    case 'switching':
      return t('source.switching')
    case 'replay-complete':
      return t('source.replayComplete')
    case 'replay':
      return t('source.replay')
    case 'live':
      return t('source.live')
    default:
      return `${t('controls.source')}: ${state.status}`
  }
}

function incidentKey(incident: IncidentDto): string {
  // The detector sorts route ids and changes the row id at each slot boundary.
  return incident.routeIds.length > 0
    ? `routes:${JSON.stringify(incident.routeIds)}`
    : `row:${incident.id}`
}

function formatLatencyMs(value: number | null): string {
  if (value === null) {
    return '—'
  }
  if (value < 1000) {
    return `${Math.round(value)} ms`
  }
  return `${(value / 1000).toFixed(2)} s`
}

/** Padding that keeps a focused point in the free map area beside the open side panel. */
function sidePanelPadding(map: MapRef): CameraPadding {
  const container = map.getContainer()
  const panel = container.parentElement?.querySelector('.side-panel')
  if (!(panel instanceof HTMLElement)) {
    return NO_CAMERA_PADDING
  }
  return panelCameraPadding(container.getBoundingClientRect(), panel.getBoundingClientRect())
}

/** Prefer the painted incident marker so the corridor is centred where it is drawn. */
function renderedIncidentPoint(map: MapRef, key: string): [number, number] | null {
  const match = map.queryRenderedFeatures({ layers: [INCIDENT_LAYER_ID] })
    .find((feature) => feature.properties?.key === key)
  if (match?.geometry.type !== 'Point') {
    return null
  }
  const [lon, lat] = match.geometry.coordinates
  return typeof lon === 'number' && typeof lat === 'number' ? [lon, lat] : null
}

/** Marks the open vehicle so the map can draw a ring without changing its delay colour. */
function markSelectedVehicle(
  geojson: ReturnType<typeof useSmoothVehicleGeoJson>,
  vehicleId: string | null,
): ReturnType<typeof useSmoothVehicleGeoJson> {
  if (!vehicleId) {
    return geojson
  }
  return {
    type: 'FeatureCollection',
    features: geojson.features.map((feature) => ({
      ...feature,
      properties: {
        ...feature.properties,
        selected: feature.properties.vehicleId === vehicleId,
      },
    })),
  }
}

/** Prefer the painted marker so a gliding vehicle is centred where it is drawn. */
function renderedSelectionPoint(
  map: MapRef,
  selection: Selection | null,
): [number, number] | null {
  if (!selection || (selection.kind !== 'stop' && selection.kind !== 'vehicle')) {
    return null
  }

  const layers =
    selection.kind === 'stop' ? [STOP_LAYER_ID] : [HIT_LAYER_ID, ICON_LAYER_ID]
  const features = map.queryRenderedFeatures({ layers })
  const match = features.find((feature) =>
    selection.kind === 'stop'
      ? feature.properties?.stopId === selection.stop.stopId
      : feature.properties?.vehicleId === selection.vehicleId,
  )
  if (match?.geometry.type !== 'Point') {
    return null
  }
  const [lon, lat] = match.geometry.coordinates
  return typeof lon === 'number' && typeof lat === 'number' ? [lon, lat] : null
}

function boundsFromMap(map: {
  getBounds(): { getWest(): number; getSouth(): number; getEast(): number; getNorth(): number }
}): GeoBoundingBox {
  const b = map.getBounds()
  return {
    west: b.getWest(),
    south: b.getSouth(),
    east: b.getEast(),
    north: b.getNorth(),
  }
}

function statusLabel(
  t: (key: MessageKey, vars?: Record<string, string | number>) => string,
  status: string,
  subscribing: boolean,
  count: number,
  error: string | null,
  stopsQuery: { isPending: boolean; isError: boolean },
  routeFiltered = false,
): string {
  if (error) {
    return error
  }
  if (stopsQuery.isError) {
    return t('status.stopsFailed')
  }
  if (stopsQuery.isPending) {
    return t('status.stopsLoading')
  }
  switch (status) {
    case 'connecting':
      return t('status.connecting')
    case 'reconnecting':
      return t('status.reconnecting')
    case 'disconnected':
      return t('status.disconnected')
    case 'connected':
      if (subscribing) {
        return t('status.listening')
      }
      if (routeFiltered) {
        return count === 0 ? t('status.noVehiclesOnRoute') : t('status.vehiclesOnRoute', { count })
      }
      return count === 0 ? t('status.noVehicles') : t('status.vehicles', { count })
    default:
      return status
  }
}
