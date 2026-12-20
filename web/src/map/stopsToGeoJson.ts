import type { StopDto } from '../api/types'
import { mapFeatureId } from './mapFeatureId'

export type StopFeatureCollection = {
  type: 'FeatureCollection'
  features: Array<{
    type: 'Feature'
    id: number
    properties: {
      stopId: string
      name: string | null
    }
    geometry: { type: 'Point'; coordinates: [number, number] }
  }>
}

/**
 * Boarding stops only (`location_type` 0). Stations and entrances stay out of
 * the click layer so arrivals queries hit real stop ids.
 */
export function stopsToGeoJson(stops: readonly StopDto[]): StopFeatureCollection {
  const features: StopFeatureCollection['features'] = []
  for (const stop of stops) {
    if (stop.locationType !== 0) {
      continue
    }
    features.push({
      type: 'Feature',
      id: mapFeatureId(`stop:${stop.stopId}`),
      properties: {
        stopId: stop.stopId,
        name: stop.name,
      },
      geometry: {
        type: 'Point',
        coordinates: [stop.lon, stop.lat],
      },
    })
  }
  return { type: 'FeatureCollection', features }
}

/**
 * Highlight points for known catalogue stops. Missing ids are skipped so a stale
 * next-stop hash cannot draw a phantom marker.
 */
export function stopsByIdToGeoJson(
  stopIds: readonly string[],
  stops: ReadonlyMap<string, StopDto>,
): StopFeatureCollection {
  const features: StopFeatureCollection['features'] = []
  const seen = new Set<string>()
  for (const stopId of stopIds) {
    if (seen.has(stopId)) {
      continue
    }
    seen.add(stopId)
    const stop = stops.get(stopId)
    if (!stop) {
      continue
    }
    features.push({
      type: 'Feature',
      id: mapFeatureId(`stop:${stop.stopId}`),
      properties: {
        stopId: stop.stopId,
        name: stop.name,
      },
      geometry: {
        type: 'Point',
        coordinates: [stop.lon, stop.lat],
      },
    })
  }
  return { type: 'FeatureCollection', features }
}
