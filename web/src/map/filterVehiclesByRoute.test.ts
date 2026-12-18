import { describe, expect, it } from 'vitest'
import { filterVehiclesByRoute } from './filterVehiclesByRoute'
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

describe('filterVehiclesByRoute', () => {
  it('returns the same map when no route is selected', () => {
    const input = new Map([['a', vehicle({ vehicleId: 'a', routeId: '1009' })]])
    expect(filterVehiclesByRoute(input, null)).toBe(input)
  })

  it('keeps only exact route id matches', () => {
    const input = new Map([
      ['a', vehicle({ vehicleId: 'a', routeId: '1009' })],
      ['b', vehicle({ vehicleId: 'b', routeId: '2015' })],
      ['c', vehicle({ vehicleId: 'c', routeId: null })],
    ])
    expect([...filterVehiclesByRoute(input, '1009').keys()]).toEqual(['a'])
  })
})
