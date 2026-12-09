import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { ApiNotFoundError } from '../api/fetchJson'
import { formatClock, formatDelay } from '../api/format'
import { fetchStopArrivals, fetchStopEvents } from '../api/realtime'
import type { StopDto } from '../api/types'
import { QueryState } from './QueryState'
import { visibleArrivals } from './visibleArrivals'

type StopPanelProps = {
  feedId: string
  stop: StopDto
  onClose: () => void
  onOpenRoute: (routeId: string) => void
}

/**
 * Side panel for one stop: upcoming arrivals and recent observed events.
 */
export function StopPanel({ feedId, stop, onClose, onOpenRoute }: StopPanelProps) {
  const refreshInterval = feedId === 'hsl' ? 5_000 : 30_000
  const query = useQuery({
    queryKey: ['stop-events', feedId, stop.stopId],
    queryFn: ({ signal }) => fetchStopEvents(stop.stopId, feedId, signal),
    refetchInterval: refreshInterval,
  })
  const upcoming = useQuery({
    queryKey: ['stop-arrivals', feedId, stop.stopId],
    queryFn: ({ signal }) => fetchStopArrivals(stop.stopId, feedId, signal),
    staleTime: 0,
    gcTime: 0,
    refetchInterval: refreshInterval,
  })
  const board = upcoming.data
  const updatedAt = upcoming.dataUpdatedAt
  const [cutoff, setCutoff] = useState(0)
  useEffect(() => {
    if (!board) return
    const asOf = Date.parse(board.asOf)
    const updateClock = () => setCutoff(asOf + Math.max(0, Date.now() - updatedAt))
    const tick = window.setInterval(updateClock, 1_000)
    return () => window.clearInterval(tick)
  }, [board, updatedAt])
  const arrivals = board ? visibleArrivals(board.arrivals, Math.max(Date.parse(board.asOf), cutoff)) : []

  const errorMessage =
    query.error instanceof ApiNotFoundError
      ? 'Stop not found in the active GTFS snapshot.'
      : query.error instanceof Error
        ? query.error.message
        : null

  return (
    <aside className="side-panel" aria-label={`Stop ${stop.name ?? stop.stopId}`}>
      <header className="side-panel-header">
        <div>
          <p className="side-panel-kicker">Stop</p>
          <h2 className="side-panel-title">{stop.name ?? stop.stopId}</h2>
          <p className="side-panel-meta">id {stop.stopId}</p>
        </div>
        <button type="button" className="side-panel-close" onClick={onClose} aria-label="Close stop panel">
          ×
        </button>
      </header>

      <h3>Upcoming arrivals</h3>
      {board?.liveUnavailable && !upcoming.isError && (
        <p className="side-panel-meta" role="status">Some live forecasts are temporarily unavailable.</p>
      )}
      <QueryState
        isPending={upcoming.isPending}
        isError={upcoming.isError}
        errorMessage="Could not load upcoming arrivals."
        isEmpty={arrivals.length === 0}
        emptyMessage="No upcoming arrivals available."
      >
        <ul className="event-list">
          {arrivals.map((arrival) => (
            <li className="event-row" key={`${arrival.tripId}/${arrival.serviceDate}/${arrival.stopSequence}`}>
              <div className="event-main">
                <button type="button" className="event-route" onClick={() => onOpenRoute(arrival.routeId)}>
                  {arrival.routeLabel}
                </button>
                <time dateTime={arrival.arrivalAt}>{formatClock(arrival.arrivalAt)}</time>
              </div>
              <div className="event-meta">
                <span>{arrival.modelVersion ? `Transit Pulse · ${arrival.modelVersion}` : 'GTFS schedule'}</span>
                <span>
                  {arrival.source === 'schedule' ? 'Imported ' : 'Calculated '}
                  <time dateTime={arrival.updatedAt}>
                    {arrival.source === 'schedule' ? new Date(arrival.updatedAt).toLocaleString() : formatClock(arrival.updatedAt)}
                  </time>
                </span>
              </div>
            </li>
          ))}
        </ul>
      </QueryState>
      <h3>Observed events</h3>
      <p className="side-panel-meta">Transit Pulse Processor</p>
      <QueryState
        isPending={query.isPending}
        isError={query.isError}
        errorMessage={errorMessage}
        isEmpty={!query.isPending && !query.isError && (query.data?.length ?? 0) === 0}
        emptyMessage="No observed arrivals in the last hour."
      >
        <ul className="event-list">
          {(query.data ?? []).map((event) => (
            <li key={event.id} className="event-row">
              <div className="event-main">
                <button
                  type="button"
                  className="event-route"
                  onClick={() => onOpenRoute(event.routeId)}
                >
                  {event.routeId}
                </button>
                <span className="event-kind">{event.kind}</span>
              </div>
              <div className="event-meta">
                <span>{formatClock(event.at)}</span>
                <span>{formatDelay(event.delaySec)}</span>
              </div>
            </li>
          ))}
        </ul>
      </QueryState>
    </aside>
  )
}
