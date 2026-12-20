import { describe, expect, it } from 'vitest'
import type { StopArrival } from '../api/realtime'
import { visibleArrivals } from './visibleArrivals'

const start = Date.parse('2026-12-09T12:00:00Z')
const time = (seconds: number) => new Date(start + seconds * 1_000).toISOString()
const forecast: StopArrival = {
  tripId: 'trip', serviceDate: '2026-12-09', stopSequence: 4, routeId: '71', routeLabel: '71', vehicleId: 'tram-1',
  arrivalAt: time(40), source: 'transitPulse', updatedAt: time(0), validUntil: time(20),
  modelVersion: 'eta-lgbm-v1', scheduleFallback: { arrivalAt: time(70), updatedAt: time(-3600) },
}

describe('visibleArrivals', () => {
  it('uses the exact saved timetable occurrence at expiry and sorts by its time', () => {
    const scheduled: StopArrival = {
      ...forecast, tripId: 'another', arrivalAt: time(50), source: 'schedule',
      updatedAt: time(-3600), validUntil: null, modelVersion: null, scheduleFallback: null,
    }
    expect(visibleArrivals([forecast, scheduled], start + 19_000)).toEqual([forecast, scheduled])
    expect(visibleArrivals([forecast, scheduled], start + 20_000)).toEqual([
      scheduled,
      {
        ...forecast, ...forecast.scheduleFallback, source: 'schedule', validUntil: null,
        modelVersion: null, scheduleFallback: null,
      },
    ])
  })

  it('drops an expired prediction if its timetable entry is missing or already past', () => {
    expect(visibleArrivals([{ ...forecast, scheduleFallback: null }], start + 20_000)).toEqual([])
    expect(visibleArrivals([forecast], start + 71_000)).toEqual([])
  })
})
