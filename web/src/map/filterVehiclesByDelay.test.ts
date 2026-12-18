import { describe, expect, it } from 'vitest'
import { filterVehiclesByDelay } from './filterVehiclesByDelay'
import type { MapVehicle } from './types'

function vehicle(partial: Partial<MapVehicle> & Pick<MapVehicle, 'vehicleId'>): MapVehicle {
  return {
    lon: 0,
    lat: 0,
    bearing: null,
    routeId: null,
    tripId: null,
    delaySec: null,
    observedAt: '2026-12-18T12:00:00.000Z',
    ...partial,
  }
}

describe('filterVehiclesByDelay', () => {
  it('keeps only enabled delay buckets', () => {
    const input = new Map([
      ['ok', vehicle({ vehicleId: 'ok', delaySec: 20 })],
      ['late', vehicle({ vehicleId: 'late', delaySec: 240 })],
    ])
    expect([...filterVehiclesByDelay(input, new Set(['late'])).keys()]).toEqual(['late'])
  })
})
