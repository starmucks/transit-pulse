import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { formatClock, formatDelay } from '../api/format'
import { fetchVehicleEta } from '../api/realtime'
import type { StopDto } from '../api/types'
import type { MapVehicle } from '../map/types'
import { QueryState } from './QueryState'

type Props = {
  feedId: string
  vehicle: MapVehicle
  stops: ReadonlyMap<string, StopDto>
  onClose: () => void
  onOpenRoute: (routeId: string) => void
}

/** Current next-stop prediction for the selected vehicle. */
export function VehiclePanel({ feedId, vehicle, stops, onClose, onOpenRoute }: Props) {
  const { vehicleId, routeId, tripId } = vehicle
  const query = useQuery({
    queryKey: ['vehicle-eta', feedId, vehicleId, tripId],
    queryFn: ({ signal }) => fetchVehicleEta(feedId, vehicleId, signal),
    enabled: feedId === 'hsl' && tripId !== null,
    staleTime: 0,
    gcTime: 0,
    refetchInterval: 5_000,
  })
  const eta = query.data
  const updatedAt = query.dataUpdatedAt
  const [expiredUpdate, setExpiredUpdate] = useState<number>()
  useEffect(() => {
    if (!eta) return
    const lifetime = Date.parse(eta.validUntil) - Date.parse(eta.decisionAt)
    const handle = window.setTimeout(() => setExpiredUpdate(updatedAt), Math.max(0, updatedAt + lifetime - Date.now()))
    return () => window.clearTimeout(handle)
  }, [eta, updatedAt])
  const forecast = !query.isError && eta && eta.tripId === tripId && expiredUpdate !== updatedAt
    ? eta
    : null
  const stop = forecast && (stops.get(forecast.stopId)?.name ?? forecast.stopId)

  return (
    <aside className="side-panel" aria-label={`Vehicle ${vehicleId}`}>
      <header className="side-panel-header">
        <div>
          <p className="side-panel-kicker">Vehicle {vehicleId}</p>
          <h2 className="side-panel-title">{stop ?? 'Next stop'}</h2>
          <p className="side-panel-meta">Position at {formatClock(vehicle.observedAt)} · {formatDelay(vehicle.delaySec)}</p>
        </div>
        <button type="button" className="side-panel-close" aria-label="Close vehicle panel" onClick={onClose}>×</button>
      </header>
      {routeId && <button className="city-switcher-btn" type="button" onClick={() => onOpenRoute(routeId)}>Route {routeId}</button>}
      <QueryState
        isPending={query.isLoading}
        isError={query.isError}
        errorMessage="Could not load the next-stop forecast."
        isEmpty={!forecast}
        emptyMessage="No fresh next-stop forecast for this vehicle."
      >
        {forecast && (
          <dl className="event-list">
            <div className="event-row">
              <dt>Transit Pulse · {forecast.modelVersion}</dt>
              <dd className="forecast-time">{formatClock(forecast.predictedArrivalAt)}</dd>
              <dd className="forecast-time side-panel-meta">Calculated {formatClock(forecast.decisionAt)}</dd>
            </div>
            {forecast.scheduleAndDelayArrivalAt && (
              <div className="event-row">
                <dt>Schedule + delay</dt>
                <dd className="forecast-time">{formatClock(forecast.scheduleAndDelayArrivalAt)}</dd>
              </div>
            )}
          </dl>
        )}
      </QueryState>
    </aside>
  )
}
