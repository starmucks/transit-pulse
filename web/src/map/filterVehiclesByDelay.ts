import { delayBand, type DelayBand } from './delayBand'
import type { MapVehicle } from './types'

/** Keeps vehicles whose delay bucket is in `enabled`. Empty `enabled` hides every vehicle. */
export function filterVehiclesByDelay(
  vehicles: ReadonlyMap<string, MapVehicle>,
  enabled: ReadonlySet<DelayBand>,
): ReadonlyMap<string, MapVehicle> {
  const filtered = new Map<string, MapVehicle>()
  for (const [id, vehicle] of vehicles) {
    if (enabled.has(delayBand(vehicle.delaySec))) {
      filtered.set(id, vehicle)
    }
  }
  return filtered
}
