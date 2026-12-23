import { useQuery } from '@tanstack/react-query'
import { formatClockInTimeZone } from '../api/format'
import { fetchFeedSnapshot } from '../api/realtime'
import type { FeedSnapshotDto } from '../api/types'
import { useLocale } from '../i18n/LocaleContext'
import type { MessageKey } from '../i18n/messages'
import { cityByFeedId } from '../map/cities'
import type { VehicleMode } from '../map/routeMode'
import { modeGlyphSvg } from '../map/vehicleModeIcons'

type CitySnapshotPanelProps = {
  feedId: string
  nowMs: number | null
  refreshSec: number
  incidentCount: number | null
  onOpenIncidents: () => void
}

const SNAPSHOT_MODES: readonly VehicleMode[] = ['bus', 'tram', 'metro']

/** City name, local clock, live totals, and the active incident count when nothing is selected. */
export function CitySnapshotPanel({
  feedId,
  nowMs,
  refreshSec,
  incidentCount,
  onOpenIncidents,
}: CitySnapshotPanelProps) {
  const { locale, t } = useLocale()
  const city = cityByFeedId(feedId)
  const query = useQuery({
    queryKey: ['feed-snapshot', feedId],
    queryFn: ({ signal }) => fetchFeedSnapshot(feedId, signal),
    refetchInterval: refreshSec * 1_000,
  })
  const clockMs = nowMs ?? Date.now()

  return (
    <aside className="city-punctuality" aria-label={t(`city.${feedId}` as MessageKey)}>
      <p className="city-punctuality-city">{t(`city.${feedId}` as MessageKey)}</p>
      <dl className="city-snapshot-clock">
        <div>
          <dt>{t('snapshot.localTime')}</dt>
          <dd>{formatClockInTimeZone(clockMs, city.timeZone, locale)}</dd>
        </div>
      </dl>
      {query.isPending ? (
        <p className="city-punctuality-state">{t('snapshot.loading')}</p>
      ) : query.isError || !query.data ? (
        <p className="city-punctuality-state is-error">{t('snapshot.unavailable')}</p>
      ) : (
        <SnapshotCounts data={query.data} t={t} />
      )}
      <button
        type="button"
        className="city-snapshot-incidents"
        onClick={onOpenIncidents}
      >
        <span>{t('btn.incidents')}</span>
        <strong>{incidentCount ?? '—'}</strong>
        <span className="city-snapshot-incidents-open" aria-hidden="true">›</span>
      </button>
    </aside>
  )
}

function SnapshotCounts({
  data,
  t,
}: {
  data: FeedSnapshotDto
  t: (key: MessageKey, vars?: Record<string, string | number>) => string
}) {
  const byMode: Record<'bus' | 'tram' | 'metro', number> = {
    bus: data.bus,
    tram: data.tram,
    metro: data.metro,
  }

  return (
    <>
      <dl className="punctuality-grid city-punctuality-grid">
        <div>
          <dt>{t('snapshot.vehicles')}</dt>
          <dd>{data.vehicles}</dd>
        </div>
        <div>
          <dt>{t('snapshot.stops')}</dt>
          <dd>{data.stops}</dd>
        </div>
        <div>
          <dt>{t('snapshot.routes')}</dt>
          <dd>{data.routes}</dd>
        </div>
      </dl>
      <ul className="city-snapshot-modes">
        {SNAPSHOT_MODES.map((mode) => (
          <li key={mode}>
            <span
              className="mode-glyph"
              aria-hidden
              dangerouslySetInnerHTML={{ __html: modeGlyphSvg(mode) }}
            />
            <span>{t(`mode.${mode}` as MessageKey)}</span>
            <strong>{byMode[mode as 'bus' | 'tram' | 'metro']}</strong>
          </li>
        ))}
      </ul>
    </>
  )
}
