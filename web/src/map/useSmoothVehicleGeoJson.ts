import { useEffect, useRef, useState } from 'react'
import { modeForRoute } from './routeMode'
import {
  SmoothFleet,
  type SmoothVehicleFeatureCollection,
} from './smoothVehicles'
import type { MapVehicle } from './types'

const EMPTY: SmoothVehicleFeatureCollection = { type: 'FeatureCollection', features: [] }

/**
 * Glides vehicle markers between SignalR fixes. Panel state should keep using the
 * authoritative `vehicles` map; only the painted GeoJSON is smoothed.
 */
export function useSmoothVehicleGeoJson(
  vehicles: ReadonlyMap<string, MapVehicle>,
  feedId: string,
  cadence: boolean,
  routeTypeById: ReadonlyMap<string, number>,
): SmoothVehicleFeatureCollection {
  const fleetRef = useRef(new SmoothFleet())
  const [geojson, setGeojson] = useState<SmoothVehicleFeatureCollection>(EMPTY)

  useEffect(() => {
    fleetRef.current.clear()
    setGeojson(EMPTY)
  }, [feedId])

  useEffect(() => {
    const fleet = fleetRef.current
    const now = performance.now()
    fleet.sync(vehicles, now)

    let frame = 0
    const tick = (time: number) => {
      const { geojson: next, animating } = fleet.sample(time, cadence)
      setGeojson(stampModes(next, routeTypeById))
      if (animating) {
        frame = requestAnimationFrame(tick)
      }
    }
    frame = requestAnimationFrame(tick)
    return () => cancelAnimationFrame(frame)
  }, [vehicles, cadence, routeTypeById])

  return geojson
}

function stampModes(
  geojson: SmoothVehicleFeatureCollection,
  routeTypeById: ReadonlyMap<string, number>,
): SmoothVehicleFeatureCollection {
  return {
    type: 'FeatureCollection',
    features: geojson.features.map((feature) => ({
      ...feature,
      properties: {
        ...feature.properties,
        mode: modeForRoute(feature.properties.routeId, routeTypeById),
      },
    })),
  }
}
