type VehicleHitFeature = {
  layer?: { id?: string }
  properties?: Record<string, unknown> | null
  geometry?: { type?: string; coordinates?: unknown }
}

/**
 * Picks the vehicle whose marker is closest to the click.
 * Overlapping hit circles otherwise keep the first rendered feature, which can
 * be a neighbour, and the camera then flies to that other vehicle.
 */
export function nearestVehicleId(
  features: readonly VehicleHitFeature[],
  point: { x: number; y: number },
  project: (lngLat: [number, number]) => { x: number; y: number },
  layerIds: readonly string[],
): string | null {
  let bestId: string | null = null
  let bestDist = Number.POSITIVE_INFINITY

  for (const feature of features) {
    if (!feature.layer?.id || !layerIds.includes(feature.layer.id)) {
      continue
    }
    const vehicleId = feature.properties?.vehicleId
    if (typeof vehicleId !== 'string' || feature.geometry?.type !== 'Point') {
      continue
    }
    const coordinates = feature.geometry.coordinates
    if (!Array.isArray(coordinates) || typeof coordinates[0] !== 'number' || typeof coordinates[1] !== 'number') {
      continue
    }
    const xy = project([coordinates[0], coordinates[1]])
    const dist = (xy.x - point.x) ** 2 + (xy.y - point.y) ** 2
    if (dist < bestDist) {
      bestDist = dist
      bestId = vehicleId
    }
  }

  return bestId
}
