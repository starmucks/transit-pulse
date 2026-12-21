import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { useCallback, useState } from 'react'
import { LocaleProvider } from './i18n/LocaleContext'
import { DEFAULT_FEED_ID, feedIdFromSearch } from './map/cities'
import { BusStoryReplay } from './map/BusStoryReplay'
import { LiveMap } from './map/LiveMap'
import { StatusPage } from './StatusPage'

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      retry: 1,
    },
  },
})

/** Persist the selected feed in `?feed=` without adding a router. */
function writeFeedToUrl(feedId: string): void {
  const url = new URL(window.location.href)
  if (feedId === DEFAULT_FEED_ID) {
    url.searchParams.delete('feed')
  } else {
    url.searchParams.set('feed', feedId)
  }
  window.history.replaceState(null, '', `${url.pathname}${url.search}${url.hash}`)
}

/** App shell: TanStack Query + live map with city switcher (stage 4.3). */
export default function App() {
  const [feedId, setFeedId] = useState(() => {
    const initial = feedIdFromSearch(window.location.search)
    // Normalize unknown ?feed= values to the canonical default in the URL.
    writeFeedToUrl(initial)
    return initial
  })

  const onFeedChange = useCallback((next: string) => {
    setFeedId(next)
    writeFeedToUrl(next)
  }, [])

  return (
    <LocaleProvider>
      <QueryClientProvider client={queryClient}>
        {['/status', '/status/'].includes(window.location.pathname) ? <StatusPage />
          : new URLSearchParams(window.location.search).get('replay') === 'eta'
          ? <BusStoryReplay />
          : <LiveMap feedId={feedId} onFeedChange={onFeedChange} />}
      </QueryClientProvider>
    </LocaleProvider>
  )
}
