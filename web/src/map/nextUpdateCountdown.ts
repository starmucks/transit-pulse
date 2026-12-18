import type { MapVehicle } from './types'

function parseStampMs(value: string | null | undefined): number | null {
  if (!value) {
    return null
  }
  const ms = Date.parse(value)
  return Number.isFinite(ms) ? ms : null
}

/**
 * Newest ingest stamp in the hub map. Falls back to Redis write time, then
 * observation time, so a mid-cycle page load still knows how old the batch is.
 */
export function latestFeedUpdateMs(vehicles: Iterable<MapVehicle>): number | null {
  let latest: number | null = null
  for (const vehicle of vehicles) {
    const stampMs =
      parseStampMs(vehicle.ingestedAt) ??
      parseStampMs(vehicle.redisWrittenAt) ??
      parseStampMs(vehicle.observedAt)
    if (stampMs === null) {
      continue
    }
    if (latest === null || stampMs > latest) {
      latest = stampMs
    }
  }
  return latest
}

/**
 * Whole seconds left until the next poll, counted from the last feed ingest.
 * Zero means the poll is due or overdue.
 */
export function secondsUntilNextUpdate(
  lastUpdateMs: number,
  nowMs: number,
  intervalSec: number,
): number {
  if (!Number.isFinite(lastUpdateMs) || !Number.isFinite(nowMs) || intervalSec <= 0) {
    return 0
  }
  const remainingMs = lastUpdateMs + intervalSec * 1_000 - nowMs
  return Math.max(0, Math.ceil(remainingMs / 1_000))
}
