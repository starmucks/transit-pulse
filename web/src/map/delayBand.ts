/** Delay buckets matching the vehicle icon colours and legend. */
export type DelayBand = 'onTime' | 'delayed' | 'late'

export const DELAY_BANDS: readonly DelayBand[] = ['onTime', 'delayed', 'late']

/**
 * Maps schedule delay onto the same buckets as the map paint:
 * on time ≤ 60 s (including unknown), delayed 61–180 s, late > 180 s.
 */
export function delayBand(delaySec: number | null | undefined): DelayBand {
  const delay = delaySec ?? 0
  if (delay > 180) {
    return 'late'
  }
  if (delay > 60) {
    return 'delayed'
  }
  return 'onTime'
}
