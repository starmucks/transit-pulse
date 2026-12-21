import { describe, expect, it } from 'vitest'
import { nearestVehicleId } from './nearestVehicleHit'

const layers = ['vehicles-hit', 'vehicles-icon']

function pointFeature(layer: string, vehicleId: string, lon: number, lat: number) {
  return {
    layer: { id: layer },
    properties: { vehicleId },
    geometry: { type: 'Point', coordinates: [lon, lat] },
  }
}

describe('nearestVehicleId', () => {
  it('chooses the vehicle closest to the click when markers overlap', () => {
    const features = [
      pointFeature('vehicles-icon', '40/427', 24.94, 60.17),
      pointFeature('vehicles-icon', '40/460', 24.941, 60.17),
      pointFeature('vehicles-hit', '40/427', 24.94, 60.17),
      pointFeature('vehicles-hit', '40/460', 24.941, 60.17),
    ]
    const project = ([lon]: [number, number]) => ({ x: (lon - 24.94) * 10_000, y: 0 })

    expect(nearestVehicleId(features, { x: 10, y: 0 }, project, layers)).toBe('40/460')
    expect(nearestVehicleId(features, { x: 1, y: 0 }, project, layers)).toBe('40/427')
  })

  it('ignores stops and features without a vehicle id', () => {
    const features = [
      { layer: { id: 'stops-circle' }, properties: { stopId: '1020453' }, geometry: { type: 'Point', coordinates: [24.94, 60.17] } },
      pointFeature('vehicles-hit', '22/1523', 24.94, 60.17),
    ]
    const project = () => ({ x: 0, y: 0 })

    expect(nearestVehicleId(features, { x: 0, y: 0 }, project, layers)).toBe('22/1523')
    expect(nearestVehicleId([], { x: 0, y: 0 }, project, layers)).toBeNull()
  })
})
