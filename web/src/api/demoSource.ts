export type DemoSourceStatus = 'live' | 'replay' | 'replay-complete' | 'switching'

export type DemoSourceState = {
  mode: 'live' | 'replay'
  status: DemoSourceStatus | string
}

/** Golden-hour archive start — stop events use observation time, not wall clock. */
export const DEMO_REPLAY_EVENTS_SINCE = '2026-11-04T14:00:00.000Z'

/** When Replay is active, observed events must be queried from the golden window. */
export function stopEventsSinceForDemo(state: DemoSourceState | null | undefined): string | undefined {
  if (!state) return undefined
  if (state.mode === 'replay') return DEMO_REPLAY_EVENTS_SINCE
  if (state.status === 'replay' || state.status === 'replay-complete') return DEMO_REPLAY_EVENTS_SINCE
  return undefined
}

/** Current Live↔Replay desired mode and Ingestor status (null when the API disables the switch). */
export async function fetchDemoSource(signal?: AbortSignal): Promise<DemoSourceState | null> {
  const response = await fetch('/api/v1/demo/source', {
    headers: { Accept: 'application/json' },
    signal,
  })
  if (response.status === 404) {
    return null
  }
  if (!response.ok) {
    throw new Error(`Demo source ${response.status}`)
  }
  return (await response.json()) as DemoSourceState
}

/** Ask the API to switch Ingestor sources and clear the hot map layer. */
export async function requestDemoSource(mode: 'live' | 'replay'): Promise<DemoSourceState> {
  const response = await fetch('/api/v1/demo/source', {
    method: 'POST',
    headers: {
      Accept: 'application/json',
      'Content-Type': 'application/json',
    },
    body: JSON.stringify({ mode }),
  })
  if (!response.ok) {
    throw new Error(`Demo source switch failed (${response.status})`)
  }
  return (await response.json()) as DemoSourceState
}
