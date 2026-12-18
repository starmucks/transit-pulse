import type { MapVehicle } from './types'

/** Coarse vehicle mode used for map icons and filters. */
export type VehicleMode = 'bus' | 'tram' | 'metro' | 'rail' | 'ferry'

/** Modes shown on the live map. Ferries and trains stay in GTFS but are omitted from the hot map. */
export const VEHICLE_MODES: readonly VehicleMode[] = ['bus', 'tram', 'metro']

/** Maps a GTFS `route_type` (basic or extended) onto a display mode. */
export function modeFromRouteType(routeType: number | null | undefined): VehicleMode {
  if (routeType == null || !Number.isFinite(routeType)) {
    return 'bus'
  }
  const type = Math.trunc(routeType)
  if (type === 0 || (type >= 900 && type < 1000)) {
    return 'tram'
  }
  if (type === 1 || (type >= 400 && type < 500)) {
    return 'metro'
  }
  if (type === 2 || (type >= 100 && type < 200)) {
    return 'rail'
  }
  if (type === 4 || (type >= 1000 && type < 1100) || (type >= 1200 && type < 1300)) {
    return 'ferry'
  }
  return 'bus'
}

/** Looks up a vehicle's mode from its route id and the active GTFS catalogue. */
export function modeForRoute(
  routeId: string | null | undefined,
  routeTypeById: ReadonlyMap<string, number>,
): VehicleMode {
  if (!routeId) {
    return 'bus'
  }
  return modeFromRouteType(routeTypeById.get(routeId))
}

/** Modes that appear in the current city's route catalogue, in legend order. */
export function modesInCatalogue(routeTypeById: ReadonlyMap<string, number>): VehicleMode[] {
  const present = new Set<VehicleMode>()
  for (const routeType of routeTypeById.values()) {
    present.add(modeFromRouteType(routeType))
  }
  return VEHICLE_MODES.filter((mode) => present.has(mode))
}

/** Drops ferry and rail vehicles after the catalogue is loaded. Unknown routes stay visible. */
export function withoutOmittedModes(
  vehicles: ReadonlyMap<string, MapVehicle>,
  routeTypeById: ReadonlyMap<string, number>,
): ReadonlyMap<string, MapVehicle> {
  if (routeTypeById.size === 0) {
    return vehicles
  }
  const filtered = new Map<string, MapVehicle>()
  for (const [id, vehicle] of vehicles) {
    const mode = modeForRoute(vehicle.routeId, routeTypeById)
    if (mode !== 'ferry' && mode !== 'rail') {
      filtered.set(id, vehicle)
    }
  }
  return filtered
}
