/**
 * MapLibre GeoJSON tiles coerce feature ids with `parseInt`.
 * Slash ids such as `22/1528` would collapse to the operator prefix, so clicks
 * and labels can attach to a different vehicle. Keep a stable positive integer.
 */
const ids = new Map<string, number>()
let nextId = 1

/** Stable integer feature id for a GeoJSON source key (`vehicle:…` / `stop:…`). */
export function mapFeatureId(key: string): number {
  const existing = ids.get(key)
  if (existing !== undefined) {
    return existing
  }
  const id = nextId
  nextId += 1
  ids.set(key, id)
  return id
}
