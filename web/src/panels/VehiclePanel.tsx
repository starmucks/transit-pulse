import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { formatClock, formatDelay } from '../api/format'
import { fetchVehicleEta } from '../api/realtime'
import type { StopDto } from '../api/types'
import { useLocale } from '../i18n/LocaleContext'
import type { MessageKey } from '../i18n/messages'
import type { VehicleMode } from '../map/routeMode'
import type { MapVehicle } from '../map/types'
import { modeGlyphSvg } from '../map/vehicleModeIcons'
import { QueryState } from './QueryState'

type Props = {
  feedId: string
  vehicle: MapVehicle
  mode: VehicleMode
  stops: ReadonlyMap<string, StopDto>
  onClose: () => void
  onOpenRoute: (routeId: string) => void
}

/** Current next-stop prediction for the selected vehicle. */
export function VehiclePanel({ feedId, vehicle, mode, stops, onClose, onOpenRoute }: Props) {
  const { locale, t } = useLocale()
  const { vehicleId, routeId, tripId } = vehicle
  const query = useQuery({
    queryKey: ['vehicle-eta', feedId, vehicleId, tripId],
    queryFn: ({ signal }) => fetchVehicleEta(feedId, vehicleId, signal),
    enabled: tripId !== null,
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
  const nextStopId = vehicle.nextStopId ?? forecast?.stopId ?? null
  const stop = nextStopId ? (stops.get(nextStopId)?.name ?? nextStopId) : null

  return (
    <aside className="side-panel" aria-label={`${t(`mode.${mode}` as MessageKey)} ${vehicleId}`}>
      <header className="side-panel-header">
        <div>
          <h2 className="vehicle-identity">
            <span
              className="mode-glyph"
              aria-hidden
              dangerouslySetInnerHTML={{ __html: modeGlyphSvg(mode) }}
            />
            <span>{t(`mode.${mode}` as MessageKey)}</span>
            <span>{vehicleId}</span>
          </h2>
          <p className="side-panel-kicker">{t('vehicle.nextStop')}</p>
          <p className="side-panel-title">{stop ?? '—'}</p>
          <p className="side-panel-meta">
            {t('vehicle.positionAt', {
              time: formatClock(vehicle.observedAt, locale),
              delay: formatDelay(vehicle.delaySec, locale),
            })}
          </p>
        </div>
        <button type="button" className="side-panel-close" aria-label={t('vehicle.close')} onClick={onClose}>×</button>
      </header>
      {routeId && (
        <button className="city-switcher-btn" type="button" onClick={() => onOpenRoute(routeId)}>
          {t('vehicle.route', { id: routeId })}
        </button>
      )}
      <QueryState
        isPending={query.isLoading}
        isError={query.isError}
        errorMessage={t('vehicle.etaError')}
        isEmpty={!forecast}
        emptyMessage={t('vehicle.etaEmpty')}
      >
        {forecast && (
          <dl className="event-list">
            <div className="event-row">
              <dt>Transit Pulse · {forecast.modelVersion}</dt>
              <dd className="forecast-time">{formatClock(forecast.predictedArrivalAt, locale)}</dd>
              <dd className="forecast-time side-panel-meta">
                {t('vehicle.calculated', { time: formatClock(forecast.decisionAt, locale) })}
              </dd>
            </div>
            {forecast.scheduleAndDelayArrivalAt && (
              <div className="event-row">
                <dt>{t('vehicle.scheduleDelay')}</dt>
                <dd className="forecast-time">{formatClock(forecast.scheduleAndDelayArrivalAt, locale)}</dd>
              </div>
            )}
          </dl>
        )}
      </QueryState>
    </aside>
  )
}
