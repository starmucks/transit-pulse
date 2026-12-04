import { fetchJson } from './fetchJson'
import type { FeedPunctualityDto, IncidentDto, RoutePunctualityDto, StopEventDto } from './types'
import { DEFAULT_FEED_ID } from '../map/cities'

const DEFAULT_FEED = DEFAULT_FEED_ID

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
