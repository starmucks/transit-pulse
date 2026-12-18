import { describe, expect, it } from 'vitest'
import type { MapVehicle } from '../map/types'
import { NEAR_STOP_METRES, vehiclesNearStop } from './vehiclesNearStop'

function vehicle(partial: Partial<MapVehicle> & Pick<MapVehicle, 'vehicleId' | 'lon' | 'lat'>): MapVehicle {
  return {
    bearing: null,
    routeId: null,
    tripId: null,
    delaySec: null,
    observedAt: '2026-12-17T12:00:00.000Z',
    ...partial,
  }
}

describe('vehiclesNearStop', () => {
  const stop = { lat: 60.17, lon: 24.94 }

  it('keeps vehicles inside the radius, nearest first', () => {
    const far = vehicle({ vehicleId: 'far', lon: 24.95, lat: 60.18 })
    const closer = vehicle({ vehicleId: 'closer', lon: 24.9401, lat: 60.1701 })
    const closest = vehicle({ vehicleId: 'closest', lon: 24.94, lat: 60.17 })

    expect(vehiclesNearStop([far, closer, closest], stop).map((v) => v.vehicleId)).toEqual([
      'closest',
      'closer',
    ])
  })

  it('uses the default radius', () => {
    const justInside = vehicle({ vehicleId: 'in', lon: 24.9404, lat: 60.17 })
    const justOutside = vehicle({ vehicleId: 'out', lon: 24.9412, lat: 60.17 })
    const ids = vehiclesNearStop([justInside, justOutside], stop, NEAR_STOP_METRES).map((v) => v.vehicleId)
    expect(ids).toContain('in')
    expect(ids).not.toContain('out')
  })
})
