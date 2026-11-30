import { useQueries } from '@tanstack/react-query'
import { formatAvgDelay, formatOnTimeShare } from '../api/format'
import { fetchFeedPunctuality } from '../api/realtime'
import type { FeedPunctualityDto } from '../api/types'
import { CITIES } from '../map/cities'

type CityPunctualityPanelProps = {
  feedId: string
}

/**
 * Selected-city punctuality for the UTC day plus a three-city comparison
 * (stage 4.4). Numbers come only from GET …/feeds/{feed}/punctuality.
 */
export function CityPunctualityPanel({ feedId }: CityPunctualityPanelProps) {
  const queries = useQueries({
    queries: CITIES.map((city) => ({
      queryKey: ['feed-punctuality', city.feedId],
      queryFn: ({ signal }: { signal: AbortSignal }) => fetchFeedPunctuality(city.feedId, signal),
      staleTime: 60_000,
    })),
  })

  const byFeed = new Map<string, { data?: FeedPunctualityDto; pending: boolean; error: boolean }>()
  CITIES.forEach((city, index) => {
    const query = queries[index]!
    byFeed.set(city.feedId, {
      data: query.data,
      pending: query.isPending,
      error: query.isError,
    })
  })

  const selected = byFeed.get(feedId)
  const selectedCity = CITIES.find((city) => city.feedId === feedId) ?? CITIES[0]!
  const day = selected?.data?.day ?? queries.find((q) => q.data)?.data?.day ?? null

  return (
    <aside className="city-punctuality" aria-label="City punctuality">
      <p className="map-legend-title">Punctuality · UTC day{day ? ` ${day}` : ''}</p>

      <section className="city-punctuality-selected" aria-label={`${selectedCity.label} today`}>
        <p className="city-punctuality-city">{selectedCity.label}</p>
        {selected?.pending ? (
          <p className="city-punctuality-state">Loading…</p>
        ) : selected?.error ? (
          <p className="city-punctuality-state is-error">Failed to load</p>
        ) : (
          <dl className="punctuality-grid city-punctuality-grid">
            <div>
              <dt>Arrivals</dt>
              <dd>{selected?.data?.arrivals ?? 0}</dd>
            </div>
            <div>
              <dt>On time</dt>
              <dd>
                {formatOnTimeShare(selected?.data?.onTimeArrivals ?? 0, selected?.data?.arrivals ?? 0)}
              </dd>
            </div>
            <div>
              <dt>Avg delay</dt>
              <dd>{formatAvgDelay(selected?.data?.avgArrivalDelaySec ?? null)}</dd>
            </div>
          </dl>
        )}
      </section>

      <table className="city-compare">
        <caption className="city-compare-caption">Compare cities</caption>
        <thead>
          <tr>
            <th scope="col">City</th>
            <th scope="col">Arr.</th>
            <th scope="col">On time</th>
            <th scope="col">Avg</th>
          </tr>
        </thead>
        <tbody>
          {CITIES.map((city) => {
            const row = byFeed.get(city.feedId)
            const selectedRow = city.feedId === feedId
            return (
              <tr key={city.feedId} className={selectedRow ? 'is-selected' : undefined}>
                <th scope="row">{city.label}</th>
                <td>
                  {row?.pending ? '…' : row?.error ? '—' : (row?.data?.arrivals ?? 0)}
                </td>
                <td>
                  {row?.pending || row?.error
                    ? '—'
                    : formatOnTimeShare(row?.data?.onTimeArrivals ?? 0, row?.data?.arrivals ?? 0)}
                </td>
                <td>
                  {row?.pending || row?.error
                    ? '—'
                    : formatAvgDelay(row?.data?.avgArrivalDelaySec ?? null)}
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </aside>
  )
}
