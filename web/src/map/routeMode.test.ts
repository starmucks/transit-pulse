import { describe, expect, it } from 'vitest'
import { modeForRoute, modeFromRouteType, modesInCatalogue, withoutOmittedModes } from './routeMode'
import type { MapVehicle } from './types'

describe('modeFromRouteType', () => {
  it('maps basic and extended GTFS types', () => {
    expect(modeFromRouteType(0)).toBe('tram')
    expect(modeFromRouteType(900)).toBe('tram')
    expect(modeFromRouteType(901)).toBe('tram')
    expect(modeFromRouteType(1)).toBe('metro')
    expect(modeFromRouteType(2)).toBe('rail')
    expect(modeFromRouteType(109)).toBe('rail')
    expect(modeFromRouteType(3)).toBe('bus')
    expect(modeFromRouteType(704)).toBe('bus')
    expect(modeFromRouteType(4)).toBe('ferry')
    expect(modeFromRouteType(1004)).toBe('ferry')
    expect(modeFromRouteType(1008)).toBe('ferry')
  })

  it('falls back to bus for missing types', () => {
    expect(modeFromRouteType(null)).toBe('bus')
    expect(modeFromRouteType(undefined)).toBe('bus')
  })
})

describe('modeForRoute', () => {
  it('reads the catalogue and defaults unknown routes to bus', () => {
    const types = new Map([['1009', 0], ['M1', 1]])
    expect(modeForRoute('1009', types)).toBe('tram')
    expect(modeForRoute('missing', types)).toBe('bus')
    expect(modeForRoute(null, types)).toBe('bus')
  })
})

describe('modesInCatalogue', () => {
  it('returns present modes in legend order and skips ferries and trains', () => {
    const types = new Map([
      ['bus', 3],
      ['ferry', 4],
      ['tram', 0],
      ['train', 109],
    ])
    expect(modesInCatalogue(types)).toEqual(['bus', 'tram'])
  })
})

describe('withoutOmittedModes', () => {
  it('drops ferry and rail routes once the catalogue is loaded', () => {
    const types = new Map([['550', 3], ['ferry-1', 4], ['HSL:3001', 109]])
    const vehicles = new Map<string, MapVehicle>([
      ['bus', vehicle('bus', '550')],
      ['boat', vehicle('boat', 'ferry-1')],
      ['train', vehicle('train', 'HSL:3001')],
    ])
    expect([...withoutOmittedModes(vehicles, types).keys()]).toEqual(['bus'])
  })
})

function vehicle(vehicleId: string, routeId: string): MapVehicle {
  return {
    vehicleId,
    lon: 0,
    lat: 0,
    bearing: null,
    routeId,
    tripId: null,
    delaySec: null,
    observedAt: '2026-12-18T12:00:00.000Z',
  }
}
