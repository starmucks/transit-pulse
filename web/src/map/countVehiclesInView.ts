import type { GeoBoundingBox, MapVehicle } from './types'

/** How many vehicles fall inside a lon/lat box (inclusive edges). */
export function countVehiclesInView(
  vehicles: Iterable<MapVehicle>,
  box: GeoBoundingBox | null | undefined,
): number {
  if (!box) {
    let total = 0
    for (const _ of vehicles) {
      total++
    }
    return total
  }

  let count = 0
  for (const vehicle of vehicles) {
    if (
      vehicle.lon >= box.west
      && vehicle.lon <= box.east
      && vehicle.lat >= box.south
      && vehicle.lat <= box.north
    ) {
      count++
    }
  }
  return count
}
