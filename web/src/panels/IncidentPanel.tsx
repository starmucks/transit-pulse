import type { Ref } from 'react'
import { ApiNotFoundError } from '../api/fetchJson'
import { formatAvgDelay } from '../api/format'
import type { IncidentDto } from '../api/types'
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

/** Operator view for active incidents and details about an affected corridor. */
export function IncidentPanel({
  ref, incidents, selected, isPending, error, onSelect, onBack, onClose,
}: IncidentPanelProps) {
  const errorMessage = error instanceof ApiNotFoundError
    ? 'No active GTFS snapshot for this city.'
    : error?.message ?? null

  return (
    <aside ref={ref} className="side-panel" aria-label="Incidents">
      <header className="side-panel-header">
        <h2 className="side-panel-title">Incidents</h2>
        <button type="button" className="side-panel-close" onClick={onClose} aria-label="Close incidents">
          ×
        </button>
      </header>
      {error && incidents.length > 0 ? (
        <p className="panel-state panel-state-error" role="status">Refresh failed. Showing last loaded incidents.</p>
      ) : null}
      <div aria-live="polite">
        <QueryState
          isPending={isPending}
          isError={error !== null && incidents.length === 0}
          errorMessage={errorMessage}
          isEmpty={incidents.length === 0}
          emptyMessage="No active incidents."
        >
          {selected ? (
            <section className="incident-detail">
              <button type="button" className="city-switcher-btn" onClick={onBack}>All incidents</button>
              <h3>{selected.title}</h3>
              <p>{selected.summary}</p>
              <dl className="punctuality-grid">
                <div><dt>Status</dt><dd>{selected.status}</dd></div>
                <div><dt>Mean delay</dt><dd>{formatAvgDelay(selected.meanDelaySec)}</dd></div>
                <div><dt>Started</dt><dd>{new Date(selected.startedAt).toLocaleString()}</dd></div>
                <div><dt>Updated</dt><dd>{new Date(selected.updatedAt).toLocaleString()}</dd></div>
                <div><dt>Routes</dt><dd>{selected.routeIds.join(', ') || '—'}</dd></div>
                {selected.digitrafficMessageId ? (
                  <div><dt>Digitraffic message</dt><dd>{selected.digitrafficMessageId}</dd></div>
                ) : null}
              </dl>
            </section>
          ) : (
            <ul className="incident-list">
              {incidents.map((incident) => (
                <li key={incident.id}>
                  <button type="button" className="city-switcher-btn" onClick={() => onSelect(incident)}>
                    <strong>{incident.title}</strong>
                    <span>{incident.status} · {formatAvgDelay(incident.meanDelaySec)}</span>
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
