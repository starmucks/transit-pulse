import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { ApiNotFoundError } from '../api/fetchJson'
import { formatClock, formatDelay } from '../api/format'
import { fetchStopArrivals, fetchStopEvents } from '../api/realtime'
import type { StopDto } from '../api/types'
import { useLocale } from '../i18n/LocaleContext'
import { localeTag } from '../i18n/messages'
import type { MessageKey } from '../i18n/messages'
import type { MapVehicle } from '../map/types'
import { QueryState } from './QueryState'
import { visibleArrivals } from './visibleArrivals'

type StopPanelProps = {
  feedId: string
  stop: StopDto
  nearbyVehicles?: readonly MapVehicle[]
  /** Inclusive lower bound for observed events; omit to use the API default (last hour). */
  eventsSince?: string
  onClose: () => void
  onOpenRoute: (routeId: string) => void
  onOpenVehicle?: (vehicleId: string) => void
}

function eventKindKey(kind: string): MessageKey {
  if (kind === 'arrival') return 'event.arrival'
  if (kind === 'departure') return 'event.departure'
  if (kind === 'pass' || kind === 'passed') return 'event.pass'
  return 'event.arrival'
}

/**
 * Side panel for one stop: vehicles near on the map, upcoming arrivals, and recent observed events.
 */
export function StopPanel({
  feedId,
  stop,
  nearbyVehicles = [],
  eventsSince,
  onClose,
  onOpenRoute,
  onOpenVehicle,
}: StopPanelProps) {
  const { locale, t } = useLocale()
  const refreshInterval = feedId === 'hsl' ? 5_000 : 30_000
  const query = useQuery({
    queryKey: ['stop-events', feedId, stop.stopId, eventsSince ?? 'default'],
    queryFn: ({ signal }) => fetchStopEvents(stop.stopId, feedId, signal, eventsSince),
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
    updateClock()
    const tick = window.setInterval(updateClock, 1_000)
    return () => window.clearInterval(tick)
  }, [board, updatedAt])
  const arrivals = board ? visibleArrivals(board.arrivals, Math.max(Date.parse(board.asOf), cutoff)) : []

  const errorMessage =
    query.error instanceof ApiNotFoundError
      ? t('stop.notInGtfs')
      : query.error instanceof Error
        ? query.error.message
        : null

  return (
    <aside className="side-panel" aria-label={`${t('stop.kicker')} ${stop.name ?? stop.stopId}`}>
      <header className="side-panel-header">
        <div>
          <p className="side-panel-kicker">{t('stop.kicker')}</p>
          <h2 className="side-panel-title">{stop.name ?? stop.stopId}</h2>
          <p className="side-panel-meta">id {stop.stopId}</p>
        </div>
        <button type="button" className="side-panel-close" onClick={onClose} aria-label={t('stop.close')}>
          ×
        </button>
      </header>

      {nearbyVehicles.length > 0 ? (
        <>
          <h3>{t('stop.nearby')}</h3>
          <p className="side-panel-meta">{t('stop.nearbyMeta')}</p>
          <ul className="event-list">
            {nearbyVehicles.map((vehicle) => (
              <li className="event-row" key={vehicle.vehicleId}>
                <div className="event-main">
                  {vehicle.routeId ? (
                    <button type="button" className="event-route" onClick={() => onOpenRoute(vehicle.routeId!)}>
                      {vehicle.routeId}
                    </button>
                  ) : (
                    <span className="event-route">{vehicle.vehicleId}</span>
                  )}
                  {onOpenVehicle ? (
                    <button type="button" className="event-kind" onClick={() => onOpenVehicle(vehicle.vehicleId)}>
                      {vehicle.vehicleId}
                    </button>
                  ) : (
                    <span className="event-kind">{vehicle.vehicleId}</span>
                  )}
                </div>
              </li>
            ))}
          </ul>
        </>
      ) : null}

      <h3>{t('stop.upcoming')}</h3>
      {board?.liveUnavailable && !upcoming.isError && (
        <p className="side-panel-meta" role="status">{t('stop.liveUnavailable')}</p>
      )}
      <QueryState
        isPending={upcoming.isPending}
        isError={upcoming.isError}
        errorMessage={t('stop.arrivalsError')}
        isEmpty={arrivals.length === 0}
        emptyMessage={t('stop.arrivalsEmpty')}
      >
        <ul className="event-list">
          {arrivals.map((arrival) => (
            <li className="event-row" key={`${arrival.tripId}/${arrival.serviceDate}/${arrival.stopSequence}`}>
              <div className="event-main">
                <button type="button" className="event-route" onClick={() => onOpenRoute(arrival.routeId)}>
                  {arrival.routeLabel}
                </button>
                <time dateTime={arrival.arrivalAt}>{formatClock(arrival.arrivalAt, locale)}</time>
              </div>
              <div className="event-meta">
                <span>
                  {arrival.modelVersion
                    ? `Transit Pulse · ${arrival.modelVersion}`
                    : t('stop.gtfsSchedule')}
                </span>
                <span>
                  {arrival.source === 'schedule' ? t('stop.imported') : t('stop.calculated')}
                  <time dateTime={arrival.updatedAt}>
                    {arrival.source === 'schedule'
                      ? new Date(arrival.updatedAt).toLocaleString(localeTag(locale))
                      : formatClock(arrival.updatedAt, locale)}
                  </time>
                </span>
              </div>
            </li>
          ))}
        </ul>
      </QueryState>
      <h3>{t('stop.observed')}</h3>
      <p className="side-panel-meta">{t('stop.observedMeta')}</p>
      <QueryState
        isPending={query.isPending}
        isError={query.isError}
        errorMessage={errorMessage}
        isEmpty={!query.isPending && !query.isError && (query.data?.length ?? 0) === 0}
        emptyMessage={t('stop.eventsEmpty')}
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
                <span className="event-kind">{t(eventKindKey(event.kind))}</span>
              </div>
              <div className="event-meta">
                <span>{formatClock(event.at, locale)}</span>
                <span>{formatDelay(event.delaySec, locale)}</span>
              </div>
            </li>
          ))}
        </ul>
      </QueryState>
    </aside>
  )
}
