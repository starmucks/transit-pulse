import { describe, expect, it } from 'vitest'
import { filterVehiclesByMode } from './filterVehiclesByMode'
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

describe('filterVehiclesByMode', () => {
  const types = new Map([
    ['1009', 0],
    ['550', 3],
  ])

  it('keeps only enabled modes', () => {
    const input = new Map([
      ['tram', vehicle({ vehicleId: 'tram', routeId: '1009' })],
      ['bus', vehicle({ vehicleId: 'bus', routeId: '550' })],
    ])
    expect([...filterVehiclesByMode(input, new Set(['tram']), types).keys()]).toEqual(['tram'])
  })
})
