import { describe, expect, it } from 'vitest'
import { latestFeedUpdateMs, secondsUntilNextUpdate } from './nextUpdateCountdown'
import type { MapVehicle } from './types'

function vehicle(
  vehicleId: string,
  stamps: Partial<Pick<MapVehicle, 'observedAt' | 'ingestedAt' | 'redisWrittenAt'>>,
): MapVehicle {
  return {
    vehicleId,
    lon: 5.3,
    lat: 60.4,
    bearing: null,
    routeId: '1',
    tripId: null,
    delaySec: 0,
    observedAt: stamps.observedAt ?? '2026-11-04T14:00:00.000Z',
    ingestedAt: stamps.ingestedAt,
    redisWrittenAt: stamps.redisWrittenAt,
  }
}

describe('latestFeedUpdateMs', () => {
  it('prefers the newest ingest stamp over observation time', () => {
    expect(
      latestFeedUpdateMs([
        vehicle('a', {
          observedAt: '2026-11-04T14:00:40.000Z',
          ingestedAt: '2026-11-04T14:00:10.000Z',
        }),
        vehicle('b', {
          observedAt: '2026-11-04T14:00:05.000Z',
          ingestedAt: '2026-11-04T14:00:25.000Z',
        }),
      ]),
    ).toBe(Date.parse('2026-11-04T14:00:25.000Z'))
  })

  it('falls back when ingest time is missing', () => {
    expect(
      latestFeedUpdateMs([
        vehicle('a', {
          observedAt: '2026-11-04T14:00:00.000Z',
          redisWrittenAt: '2026-11-04T14:00:08.000Z',
        }),
      ]),
    ).toBe(Date.parse('2026-11-04T14:00:08.000Z'))
  })

  it('returns null when nothing can be parsed', () => {
    expect(latestFeedUpdateMs([])).toBeNull()
    expect(latestFeedUpdateMs([vehicle('a', { observedAt: 'bad' })])).toBeNull()
  })
})

describe('secondsUntilNextUpdate', () => {
  it('counts down from the last feed ingest, including a mid-cycle start', () => {
    expect(secondsUntilNextUpdate(1_000, 1_000, 30)).toBe(30)
    expect(secondsUntilNextUpdate(1_000, 1_001, 30)).toBe(30)
    expect(secondsUntilNextUpdate(1_000, 16_000, 30)).toBe(15)
    expect(secondsUntilNextUpdate(1_000, 21_000, 30)).toBe(10)
    expect(secondsUntilNextUpdate(1_000, 31_000, 30)).toBe(0)
    expect(secondsUntilNextUpdate(1_000, 40_000, 30)).toBe(0)
  })
})
