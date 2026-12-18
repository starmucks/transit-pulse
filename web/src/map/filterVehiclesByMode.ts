import { modeForRoute, type VehicleMode } from './routeMode'
import type { MapVehicle } from './types'

/** Keeps vehicles whose route mode is in `enabled`. Empty `enabled` hides every vehicle. */
export function filterVehiclesByMode(
  vehicles: ReadonlyMap<string, MapVehicle>,
  enabled: ReadonlySet<VehicleMode>,
  routeTypeById: ReadonlyMap<string, number>,
): ReadonlyMap<string, MapVehicle> {
  const filtered = new Map<string, MapVehicle>()
  for (const [id, vehicle] of vehicles) {
    if (enabled.has(modeForRoute(vehicle.routeId, routeTypeById))) {
      filtered.set(id, vehicle)
    }
  }
  return filtered
}
