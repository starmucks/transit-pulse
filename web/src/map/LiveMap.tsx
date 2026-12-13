import { useQuery } from '@tanstack/react-query'
import { useCallback, useLayoutEffect, useMemo, useRef, useState } from 'react'
import Map, {
  Layer,
  NavigationControl,
  Source,
  type MapLayerMouseEvent,
  type MapRef,
  type ViewStateChangeEvent,
} from 'react-map-gl/maplibre'
import 'maplibre-gl/dist/maplibre-gl.css'
import { fetchRouteShapes, fetchStops } from '../api/catalogue'
import { fetchIncidents } from '../api/realtime'
import type { IncidentDto, StopDto } from '../api/types'
import { isLatencyBenchEnabled, useLatencyBench } from '../perf/useLatencyBench'
import { createCadenceProbe } from '../perf/markerCadence'
import { CityPunctualityPanel } from '../panels/CityPunctualityPanel'
import { IncidentPanel } from '../panels/IncidentPanel'
import { RoutePanel } from '../panels/RoutePanel'
import { StopPanel } from '../panels/StopPanel'
import { VehiclePanel } from '../panels/VehiclePanel'
import { CITIES, cityByFeedId, DEFAULT_FEED_ID, MAP_STYLE_URL } from './cities'
import { shapesToGeoJson } from './shapesToGeoJson'
import { stopsToGeoJson } from './stopsToGeoJson'
import type { GeoBoundingBox, MapVehicle } from './types'
import { useVehicleHub } from './useVehicleHub'

const VEHICLE_SOURCE_ID = 'vehicles'
const CIRCLE_LAYER_ID = 'vehicles-circle'
const LABEL_LAYER_ID = 'vehicles-label'
const STOP_SOURCE_ID = 'stops'
const STOP_LAYER_ID = 'stops-circle'
const SHAPE_SOURCE_ID = 'route-shapes'
const SHAPE_LAYER_ID = 'route-shapes-line'
const INCIDENT_LAYER_ID = 'incidents-circle'
const NO_INCIDENTS: readonly IncidentDto[] = []

/** Matches circle-color thresholds in the vehicles layer. */
const DELAY_LEGEND = [
  { color: '#0f7a6e', label: 'On time (≤1 min)' },
  { color: '#c98a1a', label: 'Delayed (1–3 min)' },
  { color: '#b33b5a', label: 'Late (>3 min)' },
] as const

type LiveMapProps = {
  feedId?: string
  onFeedChange?: (feedId: string) => void
}

type Selection =
  | { kind: 'stop'; stop: StopDto }
  | { kind: 'route'; routeId: string }
  | { kind: 'vehicle'; vehicleId: string }
  | { kind: 'incidents'; incidentKey?: string }

type VehicleFeatureCollection = {
  type: 'FeatureCollection'
  features: Array<{
    type: 'Feature'
    id: string
    properties: {
      vehicleId: string
      routeId: string | null
      delaySec: number | null
      bearing: number | null
    }
    geometry: { type: 'Point'; coordinates: [number, number] }
  }>
}

/**
 * Full-bleed live map: city switcher, viewport-following SignalR subscription,
 * stop click → arrivals panel, vehicle click → vehicle forecast and route link.
 */
export function LiveMap({
  feedId = DEFAULT_FEED_ID,
  onFeedChange,
}: LiveMapProps) {
  const city = cityByFeedId(feedId)
  const mapRef = useRef<MapRef>(null)
  const incidentPanelRef = useRef<HTMLElement>(null)
  const pendingIncidentLocation = useRef<string | null>(null)
  const [viewport, setViewport] = useState<GeoBoundingBox | null>(() => cityByFeedId(feedId).viewport)
  const [selection, setSelection] = useState<Selection | null>(null)
  const routeId = selection?.kind === 'route' ? selection.routeId : null
  const benchEnabled = isLatencyBenchEnabled()
  const { stats: latencyStats, noteSample } = useLatencyBench(benchEnabled)

  const { vehicles, status, subscribing, error, vehicleCount } = useVehicleHub({
    feedId: city.feedId,
    viewport,
    routeId,
    onAcceptedDelta: noteSample,
  })
  const selectedVehicle = selection?.kind === 'vehicle' ? vehicles.get(selection.vehicleId) : undefined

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

  const incidentsQuery = useQuery({
    queryKey: ['incidents', city.feedId],
    queryFn: ({ signal }) => fetchIncidents(city.feedId, signal),
    refetchInterval: 30_000,
  })
  const incidents = incidentsQuery.data ?? NO_INCIDENTS
  const selectedIncidentKey = selection?.kind === 'incidents' ? selection.incidentKey : undefined
  const selectedIncident = useMemo(
    () => selectedIncidentKey === undefined
      ? undefined
      : incidents.find((incident) => incidentKey(incident) === selectedIncidentKey),
    [incidents, selectedIncidentKey],
  )

  useLayoutEffect(() => {
    const requestedKey = pendingIncidentLocation.current
    pendingIncidentLocation.current = null
    const map = mapRef.current
    const panel = incidentPanelRef.current
    if (!map || !panel || !selectedIncident || selectedIncidentKey !== requestedKey) {
      return
    }

    const viewport = map.getContainer().getBoundingClientRect()
    const panelBounds = panel.getBoundingClientRect()
    const leftWidth = panelBounds.left - viewport.left
    const topHeight = panelBounds.top - viewport.top
    // Centre in the larger strip beside the panel or above the mobile sheet.
    const offset: [number, number] = leftWidth * viewport.height > topHeight * viewport.width
      ? [(leftWidth - viewport.width) / 2, 0]
      : [0, (topHeight - viewport.height) / 2]
    map.easeTo({ center: [selectedIncident.lon, selectedIncident.lat], offset })
  }, [selectedIncident, selectedIncidentKey])

  /** Switch city from the chrome control: reset UI, Subscribe bbox, and camera together. */
  const selectCity = useCallback(
    (nextFeedId: string) => {
      if (nextFeedId === city.feedId) {
        return
      }
      const next = cityByFeedId(nextFeedId)
      setSelection(null)
      setViewport(next.viewport)
      mapRef.current?.flyTo({
        center: [next.center.longitude, next.center.latitude],
        zoom: next.center.zoom,
        duration: 900,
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
    () => cadence ? createCadenceProbe(CIRCLE_LAYER_ID) : undefined,
    [cadence],
  )
  const vehicleGeoJson = useMemo(() => vehiclesToGeoJson(vehicles, cadence), [vehicles, cadence])
  const stopGeoJson = useMemo(() => stopsToGeoJson(stopsQuery.data ?? []), [stopsQuery.data])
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
  }, [])

  const onMoveEnd = useCallback((event: ViewStateChangeEvent) => {
    setViewport(boundsFromMap(event.target))
  }, [])

  const openRoute = useCallback((nextRouteId: string) => {
    setSelection({ kind: 'route', routeId: nextRouteId })
  }, [])

  function locateIncident(incident: IncidentDto) {
    const key = incidentKey(incident)
    pendingIncidentLocation.current = key
    setSelection({ kind: 'incidents', incidentKey: key })
  }

  const onClick = useCallback(
    (event: MapLayerMouseEvent) => {
      const incidentHit = event.features?.find((feature) => feature.layer?.id === INCIDENT_LAYER_ID)
      const key = incidentHit?.properties?.key
      if (typeof key === 'string') {
        setSelection({ kind: 'incidents', incidentKey: key })
        return
      }

      const vehicleHit = event.features?.find((feature) => feature.layer?.id === CIRCLE_LAYER_ID)
      const vehicleId = vehicleHit?.properties?.vehicleId
      if (typeof vehicleId === 'string') {
        setSelection({ kind: 'vehicle', vehicleId })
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
    [stopById],
  )

  const tagline =
    selection?.kind === 'route'
      ? `Route ${selection.routeId} · live vehicles + punctuality`
      : selection?.kind === 'stop'
        ? `Stop ${selection.stop.name ?? selection.stop.stopId}`
        : city.taglineIdle

  return (
    <div className="live-map">
      <Map
        ref={mapRef}
        initialViewState={city.center}
        mapStyle={MAP_STYLE_URL}
        attributionControl={false}
        interactiveLayerIds={[CIRCLE_LAYER_ID, STOP_LAYER_ID, INCIDENT_LAYER_ID]}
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

        <Source id={VEHICLE_SOURCE_ID} type="geojson" data={vehicleGeoJson}>
          <Layer
            id={CIRCLE_LAYER_ID}
            type="circle"
            paint={{
              'circle-radius': ['interpolate', ['linear'], ['zoom'], 11, 3.5, 14, 6, 16, 8],
              'circle-color': [
                'case',
                ['>', ['coalesce', ['get', 'delaySec'], 0], 180],
                '#b33b5a',
                ['>', ['coalesce', ['get', 'delaySec'], 0], 60],
                '#c98a1a',
                '#0f7a6e',
              ],
              'circle-stroke-width': 1.25,
              'circle-stroke-color': '#10242b',
              'circle-opacity': 0.92,
            }}
          />
          <Layer
            id={LABEL_LAYER_ID}
            type="symbol"
            minzoom={14}
            layout={{
              'text-field': ['coalesce', ['get', 'routeId'], ''],
              'text-size': 10,
              'text-font': ['Noto Sans Bold', 'Arial Unicode MS Bold'],
              'text-offset': [0, 1.15],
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
        <p className="brand">Transit Pulse</p>
        <div className="city-switcher" role="group" aria-label="Map controls">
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
                {option.label}
              </button>
            )
          })}
          <button
            type="button"
            className={selection?.kind === 'incidents' ? 'city-switcher-btn is-selected' : 'city-switcher-btn'}
            aria-pressed={selection?.kind === 'incidents'}
            onClick={() => setSelection(selection?.kind === 'incidents' ? null : { kind: 'incidents' })}
          >
            Incidents
          </button>
          <a className="city-switcher-btn" href="?replay=eta">ETA replay</a>
          <a className="city-switcher-btn" href="/status" target="_blank" rel="noopener">Status ↗</a>
        </div>
        <p className="tagline">{tagline}</p>
        <p className={`status status-${status}`} aria-live="polite">
          {statusLabel(status, subscribing, vehicleCount, error, stopsQuery)}
        </p>
      </header>

      {selection?.kind === 'stop' ? (
        <StopPanel
          feedId={city.feedId}
          stop={selection.stop}
          onClose={() => setSelection(null)}
          onOpenRoute={openRoute}
        />
      ) : null}

      {selection?.kind === 'route' ? (
        <RoutePanel
          feedId={city.feedId}
          routeId={selection.routeId}
          vehicleCount={vehicleCount}
          onClose={() => setSelection(null)}
        />
      ) : null}

      {selectedVehicle ? (
        <VehiclePanel feedId={city.feedId} vehicle={selectedVehicle} stops={stopById}
          onClose={() => setSelection(null)} onOpenRoute={openRoute} />
      ) : null}

      {selection?.kind === 'incidents' ? (
        <IncidentPanel
          ref={incidentPanelRef}
          incidents={incidents}
          selected={selectedIncident}
          isPending={incidentsQuery.isPending}
          error={incidentsQuery.error}
          onSelect={locateIncident}
          onBack={() => setSelection({ kind: 'incidents' })}
          onClose={() => setSelection(null)}
        />
      ) : null}

      {selection === null || (selection.kind === 'vehicle' && !selectedVehicle)
        ? <CityPunctualityPanel feedId={city.feedId} /> : null}

      <aside className="map-legend" aria-label="Vehicle delay colours and incident markers">
        <p className="map-legend-title">Delay</p>
        <ul className="map-legend-list">
          {DELAY_LEGEND.map((item) => (
            <li key={item.label}>
              <span className="map-legend-swatch" style={{ background: item.color }} aria-hidden />
              <span>{item.label}</span>
            </li>
          ))}
          <li>
            <span className="map-legend-swatch incident-swatch" aria-hidden />
            <span>Incident</span>
          </li>
        </ul>
      </aside>

      {benchEnabled ? (
        <aside className="latency-bench" aria-label="Source to map latency">
          <p className="map-legend-title">Source → map</p>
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

function vehiclesToGeoJson(vehicles: ReadonlyMap<string, MapVehicle>, cadence: boolean): VehicleFeatureCollection {
  const features: VehicleFeatureCollection['features'] = []
  for (const vehicle of vehicles.values()) {
    features.push({
      type: 'Feature',
      id: vehicle.vehicleId,
      properties: {
        vehicleId: vehicle.vehicleId,
        ...(cadence && {
          observedAt: vehicle.observedAt,
          ingestedMs: vehicle.ingestedAt ? Date.parse(vehicle.ingestedAt) : null,
        }),
        routeId: vehicle.routeId,
        delaySec: vehicle.delaySec,
        bearing: vehicle.bearing,
      },
      geometry: {
        type: 'Point',
        coordinates: [vehicle.lon, vehicle.lat],
      },
    })
  }
  return { type: 'FeatureCollection', features }
}

function statusLabel(
  status: string,
  subscribing: boolean,
  count: number,
  error: string | null,
  stopsQuery: { isPending: boolean; isError: boolean },
): string {
  if (error) {
    return error
  }
  if (stopsQuery.isError) {
    return 'Stop catalogue failed to load'
  }
  if (stopsQuery.isPending) {
    return 'Loading stops…'
  }
  switch (status) {
    case 'connecting':
      return 'Connecting…'
    case 'reconnecting':
      return 'Reconnecting…'
    case 'disconnected':
      return 'Disconnected'
    case 'connected':
      if (subscribing) {
        return 'Listening for vehicles…'
      }
      return count === 0 ? 'No vehicles in this view' : `${count} vehicles in view`
    default:
      return status
  }
}
