import type { MapVehicle } from '../map/types'
import { haversineMetres } from '../map/smoothVehicles'

/** Circular map proximity — looser than the along-track detector zone (~30 m). */
export const NEAR_STOP_METRES = 50

/** Vehicles whose latest map position is within `maxMetres` of the stop. */
export function vehiclesNearStop(
  vehicles: Iterable<MapVehicle>,
  stop: { lat: number; lon: number },
  maxMetres = NEAR_STOP_METRES,
): MapVehicle[] {
  const near: { vehicle: MapVehicle; metres: number }[] = []
  for (const vehicle of vehicles) {
    const metres = haversineMetres(stop.lon, stop.lat, vehicle.lon, vehicle.lat)
    if (metres <= maxMetres) {
      near.push({ vehicle, metres })
    }
  }
  near.sort((a, b) => a.metres - b.metres)
  return near.map((row) => row.vehicle)
}
