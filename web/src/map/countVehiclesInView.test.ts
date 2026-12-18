import { describe, expect, it } from 'vitest'
import { countVehiclesInView } from './countVehiclesInView'
import type { MapVehicle } from './types'

function vehicle(partial: Partial<MapVehicle> & Pick<MapVehicle, 'vehicleId' | 'lon' | 'lat'>): MapVehicle {
  return {
    bearing: null,
    routeId: null,
    tripId: null,
    delaySec: null,
    observedAt: '2026-12-18T07:00:00.000Z',
    ...partial,
  }
}

describe('countVehiclesInView', () => {
  const box = { west: 24.9, south: 60.16, east: 24.95, north: 60.18 }

  it('counts only vehicles inside the viewport', () => {
    const vehicles = [
      vehicle({ vehicleId: 'in', lon: 24.92, lat: 60.17 }),
      vehicle({ vehicleId: 'out-east', lon: 25.0, lat: 60.17 }),
      vehicle({ vehicleId: 'out-south', lon: 24.92, lat: 60.15 }),
      vehicle({ vehicleId: 'edge', lon: 24.9, lat: 60.16 }),
    ]
    expect(countVehiclesInView(vehicles, box)).toBe(2)
  })

  it('counts the whole iterable when the box is missing', () => {
    expect(countVehiclesInView([vehicle({ vehicleId: 'a', lon: 0, lat: 0 })], null)).toBe(1)
  })
})
