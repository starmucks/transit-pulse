import type { GeoBoundingBox } from './types'

/** One selectable city on the live map (stage 4.3). */
export type CityFeed = {
  feedId: string
  label: string
  /** Initial / fly-to camera. */
  center: { longitude: number; latitude: number; zoom: number }
  /** Fallback Subscribe bbox before the map reports bounds. */
  viewport: GeoBoundingBox
  /** Feed-specific attribution; map tiles stay shared. */
  attribution: string
  /** IANA timezone for the city snapshot clock. */
  timeZone: string
  /** Position-feed poll period shown in chrome; HSL MQTT uses the snapshot cadence. */
  pollSec: number
}

const MAP_CREDIT = 'map © OpenFreeMap · © OpenStreetMap contributors'
export const MAP_STYLE_URL = 'https://tiles.openfreemap.org/styles/liberty'

/** Canonical demo cities — feed ids match API / Processor (`hsl`, `entur-sky`, `mbta`). */
export const CITIES: readonly CityFeed[] = [
  {
    feedId: 'hsl',
    label: 'Helsinki',
    center: { longitude: 24.941, latitude: 60.171, zoom: 13.2 },
    viewport: { west: 24.88, south: 60.14, east: 25.0, north: 60.2 },
    attribution: `© HSL (CC BY 4.0) · ${MAP_CREDIT}`,
    timeZone: 'Europe/Helsinki',
    pollSec: 5,
  },
  {
    feedId: 'entur-sky',
    label: 'Bergen',
    // Skyss covers Vestland, not only downtown; keep the city centered but a wider Subscribe box.
    center: { longitude: 5.328, latitude: 60.391, zoom: 11.2 },
    viewport: { west: 5.05, south: 60.25, east: 5.55, north: 60.55 },
    attribution:
      `Contains data under the Norwegian licence for Open Government data (NLOD) distributed by Entur · ${MAP_CREDIT}`,
    timeZone: 'Europe/Oslo',
    pollSec: 30,
  },
  {
    feedId: 'mbta',
    label: 'Boston',
    center: { longitude: -71.0589, latitude: 42.3601, zoom: 12.2 },
    viewport: { west: -71.18, south: 42.28, east: -70.95, north: 42.42 },
    attribution:
      `Boston transit data provided by MassDOT/MBTA. Transit Pulse is not affiliated with or endorsed by MassDOT or the MBTA · ${MAP_CREDIT}`,
    timeZone: 'America/New_York',
    pollSec: 15,
  },
] as const

export const DEFAULT_FEED_ID = CITIES[0]!.feedId

/** Resolve a feed id to a city; unknown ids fall back to Helsinki. */
export function cityByFeedId(feedId: string | null | undefined): CityFeed {
  const normalized = feedId?.trim().toLowerCase()
  if (!normalized) {
    return CITIES[0]!
  }
  return CITIES.find((city) => city.feedId === normalized) ?? CITIES[0]!
}

/** Read `?feed=` from the current URL; invalid values yield the default city. */
export function feedIdFromSearch(search: string): string {
  const value = new URLSearchParams(search).get('feed')
  return cityByFeedId(value).feedId
}
