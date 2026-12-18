import type { MapVehicle } from './types'

/** Vehicles whose `routeId` matches (exact); others are dropped. */
export function filterVehiclesByRoute(
  vehicles: ReadonlyMap<string, MapVehicle>,
  routeId: string | null | undefined,
): ReadonlyMap<string, MapVehicle> {
  const wanted = routeId?.trim()
  if (!wanted) {
    return vehicles
  }

  const filtered = new Map<string, MapVehicle>()
  for (const [id, vehicle] of vehicles) {
    if (vehicle.routeId === wanted) {
      filtered.set(id, vehicle)
    }
  }
  return filtered
}
