import { useQuery } from '@tanstack/react-query'
import { LanguageSwitcher } from './i18n/LanguageSwitcher'
import { useLocale } from './i18n/LocaleContext'
import { localeTag } from './i18n/messages'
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
  const { locale, t } = useLocale()
  const health = useQuery({
    ...polling, queryKey: ['health'], queryFn: ({ signal }) => healthCheck(bounded(signal)),
  })
  const activity = useQuery({
    ...polling, queryKey: ['map-activity'], queryFn: ({ signal }) => activityCheck(bounded(signal)),
  })
  const raw = health.isError ? null : health.data
  const state = health.isError
    ? t('status.unavailable')
    : raw === 'Healthy' ? t('status.healthy')
      : raw === 'Degraded' ? t('status.degraded')
        : raw === 'Unhealthy' ? t('status.unhealthy')
          : t('status.checking')
  const data = activity.isError ? undefined : activity.data
  const samples = data?.changesPerSecond ?? []
  const peak = Math.max(0, ...samples)
  const total = samples.reduce((sum, n) => sum + n, 0)
  const last = activity.dataUpdatedAt
  const note = activity.isError ? t('status.note.unavailable')
    : !samples.length ? t('status.note.waiting')
    : !data?.subscriptions ? t('status.note.noSubs')
    : !total ? t('status.note.quiet') : null

  return (
    <main className="service-page">
      <div className="service-body">
        <header>
          <span className="brand">Transit Pulse</span>
          <LanguageSwitcher />
          <a href="/">{t('status.back')}</a>
        </header>
        <h1>{t('status.title')}</h1>
        <section className="service-check" aria-label={t('status.apiHealth')}>
          <div><strong>{t('status.apiHealth')}</strong><p>{t('status.apiBlurb')}</p></div>
          <strong role="status" data-state={raw ?? state}>{state}</strong>
        </section>
        <section className="service-activity" aria-label={t('status.activity')}>
          <div className="service-heading">
            <h2>{t('status.activity')}</h2>
            <span>{samples.length ? t('status.lastSeconds', { n: samples.length }) : t('status.noSamples')}</span>
          </div>
          <dl>
            <div><dt>{t('status.subscriptions')}</dt><dd>{data?.subscriptions ?? '—'}</dd></div>
            <div>
              <dt>{t('status.vehicleChanges')}</dt>
              <dd>{samples.length ? total.toLocaleString(localeTag(locale)) : '—'}</dd>
            </div>
            <div>
              <dt>{t('status.updateErrors')}</dt>
              <dd className={data?.tickErrors ? 'warning' : ''}>{samples.length ? data?.tickErrors : '—'}</dd>
            </div>
          </dl>
          <div className="service-heading">
            <strong>{t('status.changesPerSecond')}</strong>
            <span>
              {samples.length
                ? t('status.peak', { n: peak.toLocaleString(localeTag(locale)) })
                : ''}
            </span>
          </div>
          <div className="service-bars" aria-hidden="true">
            {samples.map((n, i) => <i key={i} style={{ height: `${100 * n / (peak || 1)}%` }} />)}
          </div>
          <div className="service-heading">
            <span>{samples.length ? `−${samples.length} s` : ''}</span>
            <span>{t('status.now')}</span>
          </div>
          {note && <p role="status" className={activity.isError ? 'warning' : undefined}>{note}</p>}
          <p>{t('status.activityBlurb')}</p>
        </section>
        <footer>
          {t('status.footer')}
          {last > 0 && t('status.lastSample', {
            time: new Date(last).toLocaleTimeString(localeTag(locale)),
          })}
        </footer>
      </div>
    </main>
  )
}
