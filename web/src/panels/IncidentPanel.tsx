import type { Ref } from 'react'
import { ApiNotFoundError } from '../api/fetchJson'
import { formatAvgDelay } from '../api/format'
import type { IncidentDto } from '../api/types'
import { useLocale } from '../i18n/LocaleContext'
import { localeTag } from '../i18n/messages'
import type { MessageKey } from '../i18n/messages'
import { QueryState } from './QueryState'

type IncidentPanelProps = {
  ref: Ref<HTMLElement>
  incidents: readonly IncidentDto[]
  selected: IncidentDto | undefined
  isPending: boolean
  error: Error | null
  onSelect: (incident: IncidentDto) => void
  onBack: () => void
  onClose: () => void
}

function statusLabel(
  t: (key: MessageKey) => string,
  status: string,
): string {
  if (status === 'confirmed') return t('incidents.status.confirmed')
  if (status === 'unconfirmed') return t('incidents.status.unconfirmed')
  return status
}

/** Operator view for active incidents and details about an affected corridor. */
export function IncidentPanel({
  ref, incidents, selected, isPending, error, onSelect, onBack, onClose,
}: IncidentPanelProps) {
  const { locale, t } = useLocale()
  const errorMessage = error instanceof ApiNotFoundError
    ? t('incidents.noGtfs')
    : error?.message ?? null

  return (
    <aside ref={ref} className="side-panel" aria-label={t('incidents.title')}>
      <header className="side-panel-header">
        <h2 className="side-panel-title">{t('incidents.title')}</h2>
        <button type="button" className="side-panel-close" onClick={onClose} aria-label={t('incidents.close')}>
          ×
        </button>
      </header>
      {error && incidents.length > 0 ? (
        <p className="panel-state panel-state-error" role="status">{t('incidents.refreshFailed')}</p>
      ) : null}
      <div aria-live="polite">
        <QueryState
          isPending={isPending}
          isError={error !== null && incidents.length === 0}
          errorMessage={errorMessage}
          isEmpty={incidents.length === 0}
          emptyMessage={t('incidents.empty')}
        >
          {selected ? (
            <section className="incident-detail">
              <button type="button" className="city-switcher-btn" onClick={onBack}>{t('incidents.all')}</button>
              <h3>{selected.title}</h3>
              <p>{selected.summary}</p>
              <dl className="punctuality-grid">
                <div><dt>{t('incidents.status')}</dt><dd>{statusLabel(t, selected.status)}</dd></div>
                <div><dt>{t('incidents.meanDelay')}</dt><dd>{formatAvgDelay(selected.meanDelaySec, locale)}</dd></div>
                <div>
                  <dt>{t('incidents.started')}</dt>
                  <dd>{new Date(selected.startedAt).toLocaleString(localeTag(locale))}</dd>
                </div>
                <div>
                  <dt>{t('incidents.updated')}</dt>
                  <dd>{new Date(selected.updatedAt).toLocaleString(localeTag(locale))}</dd>
                </div>
                <div><dt>{t('incidents.routes')}</dt><dd>{selected.routeIds.join(', ') || '—'}</dd></div>
                {selected.digitrafficMessageId ? (
                  <div><dt>{t('incidents.digitraffic')}</dt><dd>{selected.digitrafficMessageId}</dd></div>
                ) : null}
              </dl>
            </section>
          ) : (
            <ul className="incident-list">
              {incidents.map((incident) => (
                <li key={incident.id}>
                  <button type="button" className="city-switcher-btn" onClick={() => onSelect(incident)}>
                    <strong>{incident.title}</strong>
                    <span>
                      {statusLabel(t, incident.status)} · {formatAvgDelay(incident.meanDelaySec, locale)}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </QueryState>
      </div>
    </aside>
  )
}
