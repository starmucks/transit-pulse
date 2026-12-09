import { ApiNotFoundError, fetchJson } from './fetchJson'
import type { FeedPunctualityDto, IncidentDto, RoutePunctualityDto, StopEventDto } from './types'
import { DEFAULT_FEED_ID } from '../map/cities'

const DEFAULT_FEED = DEFAULT_FEED_ID

export type StopArrival = {
  tripId: string
  serviceDate: string
  stopSequence: number
  routeId: string
  routeLabel: string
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

/** Recent observed stop events (default lookback is enforced by the API). */
export function fetchStopEvents(
  stopId: string,
  feedId = DEFAULT_FEED,
  signal?: AbortSignal,
): Promise<StopEventDto[]> {
  return fetchJson(
    `/api/v1/feeds/${encodeURIComponent(feedId)}/stops/${encodeURIComponent(stopId)}/events`,
    signal,
  )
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
