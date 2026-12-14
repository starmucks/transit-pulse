import type { Map as LibreMap } from 'maplibre-gl'

type Marker = {
  properties: { vehicleId?: string; observedAt?: string; ingestedMs?: number }
  geometry: { type: string; coordinates?: unknown }
}

type Seen = {
  observedAt: string
  x: number
  y: number
  renderedMs: number
  movedMs?: number
}

/** Compare consecutive frames from a fixed camera. Tile copies count once. */
export function createMarkerSampler() {
  let previous = new Map<string, Seen>()
  return (features: Marker[], renderedMs: number) => {
    const current = new Map<string, Seen>()
    const samples = []
    for (const { properties, geometry } of features) {
      const { vehicleId, observedAt, ingestedMs } = properties
      const point = geometry.coordinates
      if (!vehicleId || !observedAt || current.has(vehicleId) ||
        geometry.type !== 'Point' || !Array.isArray(point)) continue
      const [x, y] = point
      const last = previous.get(vehicleId)
      if (last?.observedAt === observedAt) {
        current.set(vehicleId, last)
        continue
      }
      const moved = last && (x !== last.x || y !== last.y)
      if (last) {
        samples.push({
          renderedMs,
          ingestedMs: ingestedMs ?? null,
          updateGapMs: renderedMs - last.renderedMs,
          moveGapMs: moved && last.movedMs !== undefined ? renderedMs - last.movedMs : null,
        })
      }
      current.set(vehicleId, { observedAt, x, y, renderedMs, movedMs: moved ? renderedMs : last?.movedMs })
    }
    previous = current
    return samples
  }
}

export function createCadenceProbe(layer: string) {
  const sample = createMarkerSampler()
  return ({ target }: { target: LibreMap }) => {
    const now = Date.now()
    if (target.isMoving() || !target.getLayer(layer)) {
      sample([], now)
      return
    }
    const detail = sample(target.queryRenderedFeatures({ layers: [layer] }), now)
    if (detail.length) window.dispatchEvent(new CustomEvent('transitpulse:cadence', { detail }))
  }
}
