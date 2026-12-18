import { useQuery } from '@tanstack/react-query'
import { fetchRoutes } from '../api/catalogue'
import { ApiNotFoundError } from '../api/fetchJson'
import { formatAvgDelay, formatOnTimeShare } from '../api/format'
import { fetchRouteLiveVehicles, fetchRoutePunctuality } from '../api/realtime'
import { useLocale } from '../i18n/LocaleContext'
import { QueryState } from './QueryState'

type RoutePanelProps = {
  feedId: string
  routeId: string
  onClose: () => void
}

/**
 * Side panel for route mode: live vehicles on the whole route + punctuality for the UTC day.
 */
export function RoutePanel({ feedId, routeId, onClose }: RoutePanelProps) {
  const { locale, t } = useLocale()
  const refreshInterval = feedId === 'hsl' ? 5_000 : 15_000
  const routesQuery = useQuery({
    queryKey: ['routes', feedId],
    queryFn: ({ signal }) => fetchRoutes(feedId, signal),
    staleTime: 10 * 60_000,
  })

  const liveQuery = useQuery({
    queryKey: ['route-live-vehicles', feedId, routeId],
    queryFn: ({ signal }) => fetchRouteLiveVehicles(routeId, feedId, signal),
    refetchInterval: refreshInterval,
  })

  const punctualityQuery = useQuery({
    queryKey: ['route-punctuality', feedId, routeId],
    queryFn: ({ signal }) => fetchRoutePunctuality(routeId, feedId, signal),
  })

  const route = routesQuery.data?.find((item) => item.routeId === routeId)
  const title = route?.shortName ?? route?.longName ?? routeId
  const subtitle = route?.longName && route.shortName ? route.longName : `id ${routeId}`

  const errorMessage =
    punctualityQuery.error instanceof ApiNotFoundError
      ? t('route.notInGtfs')
      : punctualityQuery.error instanceof Error
        ? punctualityQuery.error.message
        : null

  const summary = punctualityQuery.data
  const liveCount = liveQuery.data?.count
  const liveLabel =
    liveQuery.isPending && liveCount === undefined
      ? t('panel.loading')
      : liveQuery.isError
        ? t('route.vehiclesError')
        : t('route.vehicles', { count: liveCount ?? 0 })

  return (
    <aside className="side-panel" aria-label={`${t('route.kicker')} ${title}`}>
      <header className="side-panel-header">
        <div>
          <p className="side-panel-kicker">{t('route.kicker')}</p>
          <h2 className="side-panel-title">{title}</h2>
          <p className="side-panel-meta">{subtitle}</p>
        </div>
        <button type="button" className="side-panel-close" onClick={onClose} aria-label={t('route.close')}>
          ×
        </button>
      </header>

      <p className="route-live" aria-live="polite">
        {liveLabel}
      </p>

      <QueryState
        isPending={punctualityQuery.isPending}
        isError={punctualityQuery.isError}
        errorMessage={errorMessage}
        isEmpty={false}
        emptyMessage=""
      >
        {summary ? (
          <dl className="punctuality-grid">
            <div>
              <dt>{t('route.utcDay')}</dt>
              <dd>{summary.day}</dd>
            </div>
            <div>
              <dt>{t('route.arrivals')}</dt>
              <dd>{summary.arrivals}</dd>
            </div>
            <div>
              <dt>{t('route.onTime')}</dt>
              <dd>
                {formatOnTimeShare(
                  summary.onTimeArrivals,
                  summary.arrivals,
                  summary.avgArrivalDelaySec,
                )}
              </dd>
            </div>
            <div>
              <dt>{t('route.avgDelay')}</dt>
              <dd>{formatAvgDelay(summary.avgArrivalDelaySec, locale)}</dd>
            </div>
          </dl>
        ) : null}
      </QueryState>
    </aside>
  )
}
