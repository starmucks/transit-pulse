import type { GeoBoundingBox } from './types'

/** Matches MapViewportLimits.MaxSpanDegrees on the API (ADR-0017). */
export const MAX_SPAN_DEGREES = 0.5

/** True when the viewport is wider than a SignalR bbox subscription allows. */
export function viewportExceedsMaxSpan(box: GeoBoundingBox, maxSpan = MAX_SPAN_DEGREES): boolean {
  return box.east - box.west > maxSpan || box.north - box.south > maxSpan
}

/**
 * Shrinks a viewport box so longitude and latitude spans stay within the
 * API limit, keeping the geographic centre of the visible map.
 * Pass the map centre: the arithmetic mean of north/south drifts in Mercator.
 */
export function clampBbox(
  box: GeoBoundingBox,
  maxSpan = MAX_SPAN_DEGREES,
  centre?: { longitude: number; latitude: number },
): GeoBoundingBox {
  const lonSpan = box.east - box.west
  const latSpan = box.north - box.south
  const lonMid = centre?.longitude ?? (box.west + box.east) / 2
  const latMid = centre?.latitude ?? (box.south + box.north) / 2

  const halfLon = Math.min(lonSpan, maxSpan) / 2
  const halfLat = Math.min(latSpan, maxSpan) / 2

  return {
    west: lonMid - halfLon,
    east: lonMid + halfLon,
    south: latMid - halfLat,
    north: latMid + halfLat,
  }
}
