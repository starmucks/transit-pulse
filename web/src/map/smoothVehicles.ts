import { mapFeatureId } from './mapFeatureId'
import type { VehicleMode } from './routeMode'
import type { MapVehicle } from './types'

/** Metres: larger jumps (city switch / rewind) snap instead of sliding. */
export const SMOOTH_SNAP_METRES = 450

/** Animation length bounds for the glide between two GPS points. */
export const SMOOTH_DURATION_MIN_MS = 280
export const SMOOTH_DURATION_MAX_MS = 1_000

export type SmoothVehicleFeatureCollection = {
  type: 'FeatureCollection'
  features: Array<{
    type: 'Feature'
    id: number
    properties: {
      vehicleId: string
      routeId: string | null
      delaySec: number | null
      bearing: number | null
      mode?: VehicleMode
      /** True for the vehicle whose card is open. Painted as a ring, not a delay colour. */
      selected?: boolean
      observedAt?: string
      ingestedMs?: number | null
    }
    geometry: { type: 'Point'; coordinates: [number, number] }
  }>
}

type Track = {
  vehicleId: string
  routeId: string | null
  tripId: string | null
  delaySec: number | null
  observedAt: string
  ingestedAt?: string | null
  redisWrittenAt?: string | null
  fromLon: number
  fromLat: number
  fromBearing: number | null
  toLon: number
  toLat: number
  toBearing: number | null
  startMs: number
  durationMs: number
  /** Last sampled display pose (start of the next glide). */
  lon: number
  lat: number
  bearing: number | null
}

/** Ease in-out so motion starts and stops softly. */
export function smoothstep(t: number): number {
  const x = Math.min(1, Math.max(0, t))
  return x * x * (3 - 2 * x)
}

/** Shortest-path bearing blend; nulls prefer the defined end. */
export function lerpBearing(from: number | null, to: number | null, t: number): number | null {
  if (to === null) {
    return from
  }
  if (from === null) {
    return to
  }
  const diff = ((to - from + 540) % 360) - 180
  return (from + diff * t + 360) % 360
}

/** Approximate surface distance in metres (WGS 84). */
export function haversineMetres(lon1: number, lat1: number, lon2: number, lat2: number): number {
  const toRad = Math.PI / 180
  const dLat = (lat2 - lat1) * toRad
  const dLon = (lon2 - lon1) * toRad
  const a =
    Math.sin(dLat / 2) ** 2 +
    Math.cos(lat1 * toRad) * Math.cos(lat2 * toRad) * Math.sin(dLon / 2) ** 2
  return 2 * 6_371_000 * Math.asin(Math.min(1, Math.sqrt(a)))
}

function durationForGap(previousObservedAt: string, nextObservedAt: string): number {
  const prev = Date.parse(previousObservedAt)
  const next = Date.parse(nextObservedAt)
  if (!Number.isFinite(prev) || !Number.isFinite(next) || next <= prev) {
    return 600
  }
  const gap = next - prev
  return Math.min(SMOOTH_DURATION_MAX_MS, Math.max(SMOOTH_DURATION_MIN_MS, gap * 0.85))
}

function samePoint(aLon: number, aLat: number, bLon: number, bLat: number): boolean {
  return Math.abs(aLon - bLon) < 1e-7 && Math.abs(aLat - bLat) < 1e-7
}

/**
 * Keeps a display pose per vehicle and glides toward each new authoritative fix.
 * Call {@link SmoothFleet.sync} when SignalR state changes, then {@link SmoothFleet.sample} on rAF.
 */
export class SmoothFleet {
  private readonly tracks = new Map<string, Track>()

  /** Drop every track (city / feed change). */
  clear(): void {
    this.tracks.clear()
  }

  /** Align tracks with the latest hub map; starts glides when coordinates move. */
  sync(vehicles: ReadonlyMap<string, MapVehicle>, nowMs: number): void {
    const seen = new Set<string>()
    for (const vehicle of vehicles.values()) {
      seen.add(vehicle.vehicleId)
      const existing = this.tracks.get(vehicle.vehicleId)
      if (!existing) {
        this.tracks.set(vehicle.vehicleId, snapTrack(vehicle, nowMs))
        continue
      }

      // Metadata follows the hub immediately; motion may still be mid-glide.
      existing.routeId = vehicle.routeId
      existing.tripId = vehicle.tripId
      existing.delaySec = vehicle.delaySec
      existing.ingestedAt = vehicle.ingestedAt
      existing.redisWrittenAt = vehicle.redisWrittenAt

      if (samePoint(existing.toLon, existing.toLat, vehicle.lon, vehicle.lat)) {
        existing.observedAt = vehicle.observedAt
        existing.toBearing = vehicle.bearing
        continue
      }

      const display = sampleTrack(existing, nowMs)
      const jump = haversineMetres(display.lon, display.lat, vehicle.lon, vehicle.lat)
      if (jump >= SMOOTH_SNAP_METRES) {
        this.tracks.set(vehicle.vehicleId, snapTrack(vehicle, nowMs))
        continue
      }

      existing.fromLon = display.lon
      existing.fromLat = display.lat
      existing.fromBearing = display.bearing
      existing.toLon = vehicle.lon
      existing.toLat = vehicle.lat
      existing.toBearing = vehicle.bearing
      existing.startMs = nowMs
      existing.durationMs = durationForGap(existing.observedAt, vehicle.observedAt)
      existing.observedAt = vehicle.observedAt
      existing.lon = display.lon
      existing.lat = display.lat
      existing.bearing = display.bearing
    }

    for (const id of [...this.tracks.keys()]) {
      if (!seen.has(id)) {
        this.tracks.delete(id)
      }
    }
  }

  /**
   * Build GeoJSON at `nowMs`.
   * @returns `animating` when at least one vehicle is still mid-glide (keep rAF running).
   */
  sample(nowMs: number, cadence: boolean): { geojson: SmoothVehicleFeatureCollection; animating: boolean } {
    const features: SmoothVehicleFeatureCollection['features'] = []
    let animating = false
    for (const track of this.tracks.values()) {
      const pose = sampleTrack(track, nowMs)
      track.lon = pose.lon
      track.lat = pose.lat
      track.bearing = pose.bearing
      if (pose.t < 1) {
        animating = true
      }
      features.push({
        type: 'Feature',
        id: mapFeatureId(`vehicle:${track.vehicleId}`),
        properties: {
          vehicleId: track.vehicleId,
          routeId: track.routeId,
          delaySec: track.delaySec,
          bearing: pose.bearing,
          ...(cadence && {
            observedAt: track.observedAt,
            ingestedMs: track.ingestedAt ? Date.parse(track.ingestedAt) : null,
          }),
        },
        geometry: {
          type: 'Point',
          coordinates: [pose.lon, pose.lat],
        },
      })
    }
    return { geojson: { type: 'FeatureCollection', features }, animating }
  }
}

function snapTrack(vehicle: MapVehicle, nowMs: number): Track {
  return {
    vehicleId: vehicle.vehicleId,
    routeId: vehicle.routeId,
    tripId: vehicle.tripId,
    delaySec: vehicle.delaySec,
    observedAt: vehicle.observedAt,
    ingestedAt: vehicle.ingestedAt,
    redisWrittenAt: vehicle.redisWrittenAt,
    fromLon: vehicle.lon,
    fromLat: vehicle.lat,
    fromBearing: vehicle.bearing,
    toLon: vehicle.lon,
    toLat: vehicle.lat,
    toBearing: vehicle.bearing,
    startMs: nowMs,
    durationMs: 0,
    lon: vehicle.lon,
    lat: vehicle.lat,
    bearing: vehicle.bearing,
  }
}

function sampleTrack(track: Track, nowMs: number): { lon: number; lat: number; bearing: number | null; t: number } {
  if (track.durationMs <= 0) {
    return { lon: track.toLon, lat: track.toLat, bearing: track.toBearing, t: 1 }
  }
  const raw = (nowMs - track.startMs) / track.durationMs
  const t = Math.min(1, Math.max(0, raw))
  const e = smoothstep(t)
  return {
    lon: track.fromLon + (track.toLon - track.fromLon) * e,
    lat: track.fromLat + (track.toLat - track.fromLat) * e,
    bearing: lerpBearing(track.fromBearing, track.toBearing, e),
    t,
  }
}
