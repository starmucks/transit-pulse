import { ApiNotFoundError, fetchJson } from './fetchJson'
import type {
  FeedPunctualityDto,
  FeedSnapshotDto,
  IncidentDto,
  RoutePunctualityDto,
  StopEventDto,
} from './types'
import type { MapVehicle } from '../map/types'
import { DEFAULT_FEED_ID } from '../map/cities'

const DEFAULT_FEED = DEFAULT_FEED_ID

export type StopArrival = {
  tripId: string
  serviceDate: string
  stopSequence: number
  routeId: string
  routeLabel: string
  /** Live vehicle on this trip, when a nearby snapshot still serves the call. */
  vehicleId: string | null
  arrivalAt: string
  source: 'transitPulse' | 'schedule'
  updatedAt: string
  validUntil: string | null
  modelVersion: string | null
  scheduleFallback: { arrivalAt: string; updatedAt: string } | null
}

/** Upcoming timetable and model arrivals for the selected stop. */
export function fetchStopArrivals(stopId: string, feedId: string, signal?: AbortSignal) {
  return fetchJson<{ asOf: string; liveUnavailable: boolean; arrivals: StopArrival[] }>(
    `/api/v1/feeds/${encodeURIComponent(feedId)}/stops/${encodeURIComponent(stopId)}/arrivals`, signal,
  )
}

type VehicleEta = {
  tripId: string
  stopId: string
  stopSequence: number
  decisionAt: string
  validUntil: string
  modelVersion: string
  predictedArrivalAt: string
  scheduleAndDelayArrivalAt: string | null
}

/** Current hot-map position of one vehicle, or null when it is no longer live. */
export async function fetchMapVehicle(
  feedId: string,
  vehicleId: string,
  signal?: AbortSignal,
): Promise<MapVehicle | null> {
  const id = encodeURIComponent(vehicleId)
  try {
    return await fetchJson<MapVehicle>(
      `/api/v1/feeds/${encodeURIComponent(feedId)}/vehicle?vehicleId=${id}`,
      signal,
    )
  } catch (error) {
    if (error instanceof ApiNotFoundError) return null
    throw error
  }
}

/** Latest usable forecast for a vehicle, or null when the API has no current target. */
export async function fetchVehicleEta(feedId: string, vehicleId: string, signal?: AbortSignal): Promise<VehicleEta | null> {
  const id = encodeURIComponent(vehicleId)
  try {
    return await fetchJson(`/api/v1/feeds/${encodeURIComponent(feedId)}/vehicle-eta?vehicleId=${id}`, signal)
  } catch (error) {
    if (error instanceof ApiNotFoundError) return null
    throw error
  }
}

/** Recent observed stop events (default lookback is enforced by the API unless `since` is set). */
export function fetchStopEvents(
  stopId: string,
  feedId = DEFAULT_FEED,
  signal?: AbortSignal,
  since?: string,
  limit?: number,
): Promise<StopEventDto[]> {
  const params = new URLSearchParams()
  if (since) {
    params.set('since', since)
  }
  if (limit !== undefined) {
    params.set('limit', String(limit))
  }
  const query = params.size > 0 ? `?${params}` : ''
  return fetchJson(
    `/api/v1/feeds/${encodeURIComponent(feedId)}/stops/${encodeURIComponent(stopId)}/events${query}`,
    signal,
  )
}

/** Live vehicles on one route across the city covering box (not just the current viewport). */
export function fetchRouteLiveVehicles(
  routeId: string,
  feedId = DEFAULT_FEED,
  signal?: AbortSignal,
): Promise<{ count: number }> {
  return fetchJson(
    `/api/v1/feeds/${encodeURIComponent(feedId)}/routes/${encodeURIComponent(routeId)}/vehicles`,
    signal,
  )
}

/** City-scale live snapshot for the unselected map panel. */
export function fetchFeedSnapshot(
  feedId = DEFAULT_FEED,
  signal?: AbortSignal,
): Promise<FeedSnapshotDto> {
  return fetchJson(`/api/v1/feeds/${encodeURIComponent(feedId)}/snapshot`, signal)
}

/** One UTC day of route punctuality (default: today UTC). */
export function fetchRoutePunctuality(
  routeId: string,
  feedId = DEFAULT_FEED,
  signal?: AbortSignal,
): Promise<RoutePunctualityDto> {
  return fetchJson(
    `/api/v1/feeds/${encodeURIComponent(feedId)}/routes/${encodeURIComponent(routeId)}/punctuality`,
    signal,
  )
}

/** One UTC day of feed-level punctuality rolled up from the route CAGG. */
export function fetchFeedPunctuality(
  feedId = DEFAULT_FEED,
  signal?: AbortSignal,
): Promise<FeedPunctualityDto> {
  return fetchJson(`/api/v1/feeds/${encodeURIComponent(feedId)}/punctuality`, signal)
}

/** Recent active incidents across the selected city. */
export function fetchIncidents(feedId: string, signal?: AbortSignal): Promise<IncidentDto[]> {
  return fetchJson(`/api/v1/feeds/${encodeURIComponent(feedId)}/incidents`, signal)
}
