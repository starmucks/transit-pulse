import { describe, expect, it } from 'vitest'
import {
  haversineMetres,
  lerpBearing,
  SmoothFleet,
  SMOOTH_SNAP_METRES,
  smoothstep,
} from './smoothVehicles'
import type { MapVehicle } from './types'

function vehicle(partial: Partial<MapVehicle> & Pick<MapVehicle, 'vehicleId' | 'lon' | 'lat'>): MapVehicle {
  return {
    bearing: 90,
    routeId: '1009',
    tripId: 'trip-1',
    delaySec: 0,
    observedAt: '2026-11-04T14:00:00.000Z',
    ...partial,
  }
}

describe('smoothstep', () => {
  it('clamps and eases endpoints', () => {
    expect(smoothstep(0)).toBe(0)
    expect(smoothstep(1)).toBe(1)
    expect(smoothstep(0.5)).toBeCloseTo(0.5)
    expect(smoothstep(-1)).toBe(0)
    expect(smoothstep(2)).toBe(1)
  })
})

describe('lerpBearing', () => {
  it('takes the short turn across 0°', () => {
    expect(lerpBearing(350, 10, 0.5)).toBeCloseTo(0)
  })
})

describe('haversineMetres', () => {
  it('measures a short Helsinki hop', () => {
    const metres = haversineMetres(24.94, 60.17, 24.941, 60.171)
    expect(metres).toBeGreaterThan(50)
    expect(metres).toBeLessThan(200)
  })
})

describe('SmoothFleet', () => {
  it('snaps the first fix and glides to the next', () => {
    const fleet = new SmoothFleet()
    const first = vehicle({
      vehicleId: 'a',
      lon: 24.94,
      lat: 60.17,
      observedAt: '2026-11-04T14:00:00.000Z',
    })
    fleet.sync(new Map([['a', first]]), 1_000)
    const atStart = fleet.sample(1_000, false)
    expect(atStart.geojson.features[0]?.geometry.coordinates).toEqual([24.94, 60.17])
    expect(atStart.geojson.features[0]?.properties.vehicleId).toBe('a')
    expect(Number.isInteger(atStart.geojson.features[0]?.id)).toBe(true)
    expect(atStart.animating).toBe(false)

    const second = vehicle({
      vehicleId: 'a',
      lon: 24.941,
      lat: 60.171,
      observedAt: '2026-11-04T14:00:01.000Z',
    })
    fleet.sync(new Map([['a', second]]), 1_100)
    const mid = fleet.sample(1_100 + 300, false)
    expect(mid.animating).toBe(true)
    const [lon, lat] = mid.geojson.features[0]!.geometry.coordinates
    expect(lon).toBeGreaterThan(24.94)
    expect(lon).toBeLessThan(24.941)
    expect(lat).toBeGreaterThan(60.17)
    expect(lat).toBeLessThan(60.171)

    const end = fleet.sample(1_100 + 2_000, false)
    expect(end.animating).toBe(false)
    expect(end.geojson.features[0]?.geometry.coordinates).toEqual([24.941, 60.171])
  })

  it('snaps when the jump is larger than the threshold', () => {
    const fleet = new SmoothFleet()
    fleet.sync(
      new Map([['a', vehicle({ vehicleId: 'a', lon: 24.94, lat: 60.17 })]]),
      0,
    )
    // ~Boston from Helsinki — well above SMOOTH_SNAP_METRES.
    fleet.sync(
      new Map([['a', vehicle({ vehicleId: 'a', lon: -71.06, lat: 42.36 })]]),
      100,
    )
    const sample = fleet.sample(100, false)
    expect(sample.geojson.features[0]?.geometry.coordinates).toEqual([-71.06, 42.36])
    expect(sample.animating).toBe(false)
    expect(haversineMetres(24.94, 60.17, -71.06, 42.36)).toBeGreaterThan(SMOOTH_SNAP_METRES)
  })

  it('assigns distinct integer feature ids to slash vehicle ids', () => {
    const fleet = new SmoothFleet()
    fleet.sync(
      new Map([
        ['22/1528', vehicle({ vehicleId: '22/1528', lon: 24.94, lat: 60.17 })],
        ['22/1353', vehicle({ vehicleId: '22/1353', lon: 24.95, lat: 60.18 })],
      ]),
      0,
    )
    const ids = fleet.sample(0, false).geojson.features.map((feature) => feature.id)
    expect(ids).toHaveLength(2)
    expect(ids[0]).not.toBe(ids[1])
    expect(ids.every((id) => Number.isInteger(id))).toBe(true)
  })

  it('drops vehicles removed from the hub map', () => {
    const fleet = new SmoothFleet()
    fleet.sync(new Map([['a', vehicle({ vehicleId: 'a', lon: 1, lat: 2 })]]), 0)
    fleet.sync(new Map(), 10)
    expect(fleet.sample(10, false).geojson.features).toHaveLength(0)
  })
})
