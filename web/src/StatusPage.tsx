import { useQuery } from '@tanstack/react-query'
import './status.css'

type MapActivity = {
  subscriptions: number
  changesPerSecond: number[]
  tickErrors: number
}

const polling = { refetchInterval: 5000, retry: false, staleTime: 0, networkMode: 'always' } as const

async function healthCheck(signal: AbortSignal) {
  const response = await fetch('/health', { signal, cache: 'no-store' })
  const value = (await response.text()).trim()
  if (value === 'Unhealthy' || value === 'Degraded') return value
  if (response.ok && value === 'Healthy') return value
  throw new Error('Health check unavailable')
}

async function activityCheck(signal: AbortSignal): Promise<MapActivity> {
  const response = await fetch('/api/v1/map/activity', { signal, cache: 'no-store' })
  if (!response.ok) throw new Error('Map activity unavailable')
  const data: MapActivity = await response.json()
  if (!Array.isArray(data?.changesPerSecond) || data.changesPerSecond.length > 60 ||
    ![data.subscriptions, data.tickErrors, ...data.changesPerSecond].every(n => Number.isSafeInteger(n) && n >= 0)) {
    throw new Error('Invalid map activity')
  }
  return data
}

function bounded(signal: AbortSignal) {
  return AbortSignal.any([signal, AbortSignal.timeout(4000)])
}

export function StatusPage() {
  const health = useQuery({
    ...polling, queryKey: ['health'], queryFn: ({ signal }) => healthCheck(bounded(signal)),
  })
  const activity = useQuery({
    ...polling, queryKey: ['map-activity'], queryFn: ({ signal }) => activityCheck(bounded(signal)),
  })
  const state = health.isError ? 'Unavailable' : health.data ?? 'Checking…'
  const data = activity.isError ? undefined : activity.data
  const samples = data?.changesPerSecond ?? []
  const peak = Math.max(0, ...samples)
  const total = samples.reduce((sum, n) => sum + n, 0)
  const last = activity.dataUpdatedAt
  const note = activity.isError ? 'Map activity unavailable. Retrying…'
    : !samples.length ? 'Waiting for samples…'
    : !data?.subscriptions ? 'No active map subscriptions.'
    : !total ? 'No vehicle changes in this window.' : null

  return (
    <main className="service-page">
      <div className="service-body">
        <header><span className="brand">Transit Pulse</span><a href="/">← Back to map</a></header>
        <h1>Service status</h1>
        <section className="service-check" aria-label="API health">
          <div><strong>Map API</strong><p>Checks API access to the database and cache.</p></div>
          <strong role="status" data-state={state}>{state}</strong>
        </section>
        <section className="service-activity" aria-label="Map activity">
          <div className="service-heading">
            <h2>Map activity</h2>
            <span>{samples.length ? `Last ${samples.length} s` : 'No samples'}</span>
          </div>
          <dl>
            <div><dt>Subscriptions now</dt><dd>{data?.subscriptions ?? '—'}</dd></div>
            <div><dt>Vehicle changes</dt><dd>{samples.length ? total.toLocaleString('en-US') : '—'}</dd></div>
            <div><dt>Update errors</dt><dd className={data?.tickErrors ? 'warning' : ''}>{samples.length ? data?.tickErrors : '—'}</dd></div>
          </dl>
          <div className="service-heading">
            <strong>Changes per second</strong>
            <span>{samples.length ? `Peak ${peak.toLocaleString('en-US')}/s` : ''}</span>
          </div>
          <div className="service-bars" aria-hidden="true">
            {samples.map((n, i) => <i key={i} style={{ height: `${100 * n / (peak || 1)}%` }} />)}
          </div>
          <div className="service-heading"><span>{samples.length ? `−${samples.length} s` : ''}</span><span>Now</span></div>
          {note && <p role="status" className={activity.isError ? 'warning' : undefined}>{note}</p>}
          <p>Counts additions, updates and removals across map subscriptions on this server.
            A vehicle can appear in more than one view.</p>
        </section>
        <footer>Refreshes every 5 seconds while visible.
          {last > 0 && ` Last map sample at ${new Date(last).toLocaleTimeString()}.`}
        </footer>
      </div>
    </main>
  )
}
