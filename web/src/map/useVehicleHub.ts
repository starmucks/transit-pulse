import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr'
import { useEffect, useRef, useState } from 'react'
import { applyDelta } from './applyDelta'
import { DEFAULT_FEED_ID } from './cities'
import { viewportExceedsMaxSpan } from './clampBbox'
import type { ConnectionStatus, GeoBoundingBox, MapVehicle, MapVehicleDelta } from './types'

const HUB_PATH = '/hubs/vehicles'
const SUBSCRIBE_DEBOUNCE_MS = 280

type UseVehicleHubOptions = {
  feedId?: string
  /** Latest map viewport for Subscribe. */
  viewport: GeoBoundingBox | null
  enabled?: boolean
  /** Called for deltas that pass the generation filter (stage 3.8 latency bench). */
  onAcceptedDelta?: (delta: MapVehicleDelta) => void
}

type HubSyncClock = {
  /** Server `sentAt` from the last accepted delta (ms UTC). */
  sentAtMs: number
  /** Local `Date.now()` when that delta was applied. */
  receivedAtMs: number
}

type UseVehicleHubResult = {
  vehicles: ReadonlyMap<string, MapVehicle>
  status: ConnectionStatus
  /** True while a Subscribe invoke is in flight (generation not yet accepted). */
  subscribing: boolean
  error: string | null
  vehicleCount: number
  /** Last map-delta server stamp; used for chrome server/data clocks. */
  sync: HubSyncClock | null
}

type SubscribeEpoch = { current: number }

/**
 * Maintains one SignalR connection to /hubs/vehicles, re-subscribes on viewport
 * or feed change and after reconnect, and folds vehicleDelta frames into a local
 * map. Frames whose generation does not match the last Subscribe result are
 * ignored. Route highlighting is a client-side filter over this viewport map
 * (covering-box Subscribe starved route matches and cleared the map).
 */
export function useVehicleHub({
  feedId = DEFAULT_FEED_ID,
  viewport,
  enabled = true,
  onAcceptedDelta,
}: UseVehicleHubOptions): UseVehicleHubResult {
  const [vehicles, setVehicles] = useState<ReadonlyMap<string, MapVehicle>>(() => new Map())
  const [status, setStatus] = useState<ConnectionStatus>('disconnected')
  const [subscribing, setSubscribing] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [sync, setSync] = useState<HubSyncClock | null>(null)
  const connectionRef = useRef<HubConnection | null>(null)
  const viewportRef = useRef(viewport)
  viewportRef.current = viewport
  const onAcceptedDeltaRef = useRef(onAcceptedDelta)
  onAcceptedDeltaRef.current = onAcceptedDelta
  const feedIdRef = useRef(feedId)
  feedIdRef.current = feedId
  /** Generation from the last successful Subscribe; null while a Subscribe is in flight. */
  const acceptedGenerationRef = useRef<number | null>(null)
  /** Bumps on every Subscribe attempt so a stale invoke cannot win. */
  const subscribeEpochRef = useRef(0)

  // Keep one hub connection across city switches; Subscribe follows feedId.
  useEffect(() => {
    if (!enabled) {
      return
    }

    let cancelled = false
    const connection = new HubConnectionBuilder()
      .withUrl(HUB_PATH)
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
      .configureLogging(LogLevel.Warning)
      .build()

    connectionRef.current = connection

    connection.on('vehicleDelta', (delta: MapVehicleDelta) => {
      if (delta.generation !== acceptedGenerationRef.current) {
        return
      }
      onAcceptedDeltaRef.current?.(delta)
      if (delta.sentAt) {
        const sentAtMs = Date.parse(delta.sentAt)
        if (Number.isFinite(sentAtMs)) {
          setSync({ sentAtMs, receivedAtMs: Date.now() })
        }
      }
      setVehicles((prev) => applyDelta(prev, delta))
    })

    connection.onreconnecting(() => {
      setStatus('reconnecting')
      acceptedGenerationRef.current = null
      setSubscribing(false)
    })

    connection.onreconnected(async () => {
      setStatus('connected')
      setError(null)
      setVehicles(new Map())
      await subscribeCurrent(
        connection,
        feedIdRef.current,
        viewportRef.current,
        setError,
        setSubscribing,
        acceptedGenerationRef,
        subscribeEpochRef,
      )
    })

    connection.onclose(() => {
      if (!cancelled) {
        setStatus('disconnected')
        acceptedGenerationRef.current = null
        setSubscribing(false)
      }
    })

    setStatus('connecting')
    void connection
      .start()
      .then(async () => {
        if (cancelled) {
          return
        }
        setStatus('connected')
        setError(null)
        await subscribeCurrent(
          connection,
          feedIdRef.current,
          viewportRef.current,
          setError,
          setSubscribing,
          acceptedGenerationRef,
          subscribeEpochRef,
        )
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setStatus('disconnected')
          setSubscribing(false)
          setError(err instanceof Error ? err.message : 'SignalR connection failed')
        }
      })

    return () => {
      cancelled = true
      connectionRef.current = null
      acceptedGenerationRef.current = null
      subscribeEpochRef.current += 1
      void (async () => {
        try {
          if (connection.state === HubConnectionState.Connected) {
            await connection.invoke('Unsubscribe')
          }
        } catch {
          // Disconnecting; ignore unsubscribe failures.
        }
        await connection.stop()
      })()
    }
  }, [enabled])

  // Drop the previous city's sync stamp so chrome clocks do not linger across feeds.
  useEffect(() => {
    setSync(null)
  }, [feedId])

  // Follow the viewport; city switches keep the hub connection and only re-invoke Subscribe.
  useEffect(() => {
    if (!enabled || !viewport) {
      return
    }

    const connection = connectionRef.current
    if (!connection || connection.state !== HubConnectionState.Connected) {
      return
    }

    const handle = window.setTimeout(() => {
      setVehicles(new Map())
      void subscribeCurrent(
        connection,
        feedId,
        viewport,
        setError,
        setSubscribing,
        acceptedGenerationRef,
        subscribeEpochRef,
      )
    }, SUBSCRIBE_DEBOUNCE_MS)

    return () => window.clearTimeout(handle)
  }, [enabled, feedId, viewport])

  return {
    vehicles,
    status,
    subscribing,
    error,
    vehicleCount: vehicles.size,
    sync,
  }
}

async function subscribeCurrent(
  connection: HubConnection,
  feedId: string,
  viewport: GeoBoundingBox | null,
  setError: (message: string | null) => void,
  setSubscribing: (value: boolean) => void,
  acceptedGenerationRef: { current: number | null },
  subscribeEpochRef: SubscribeEpoch,
): Promise<void> {
  if (!viewport) {
    return
  }

  const epoch = ++subscribeEpochRef.current
  acceptedGenerationRef.current = null
  setSubscribing(true)
  try {
    // Wide zooms exceed the 0.5° bbox guard; omit the box so the hub uses the city covering box.
    const cityWide = viewportExceedsMaxSpan(viewport)
    const generation = await connection.invoke<number>(
      'Subscribe',
      feedId,
      cityWide ? null : viewport.west,
      cityWide ? null : viewport.south,
      cityWide ? null : viewport.east,
      cityWide ? null : viewport.north,
      null,
    )

    if (epoch !== subscribeEpochRef.current) {
      return
    }

    acceptedGenerationRef.current = generation
    setSubscribing(false)
    setError(null)
  } catch (err: unknown) {
    if (epoch !== subscribeEpochRef.current) {
      return
    }
    acceptedGenerationRef.current = null
    setSubscribing(false)
    setError(err instanceof Error ? err.message : 'Subscribe failed')
  }
}
