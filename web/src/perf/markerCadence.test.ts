import { describe, expect, it } from 'vitest'
import { createMarkerSampler } from './markerCadence'

function marker(vehicleId: string, observedAt: string, x: number) {
  return {
    properties: { vehicleId, observedAt, ingestedMs: 100 },
    geometry: { type: 'Point', coordinates: [x, 60] },
  }
}

describe('rendered vehicle cadence', () => {
  it('ignores tile copies and redraws and measures moves across stationary updates', () => {
    const sample = createMarkerSampler()
    const initial = marker('a', 't0', 24)
    const next = marker('a', 't1', 25)
    expect(sample([initial], 0)).toEqual([])
    expect(sample([initial], 900)).toEqual([])
    expect(sample([next, next], 1000)).toEqual([
      { renderedMs: 1000, ingestedMs: 100, updateGapMs: 1000, moveGapMs: null },
    ])
    expect(sample([marker('a', 't2', 25)], 2000)[0].moveGapMs).toBeNull()
    expect(sample([marker('a', 't3', 26)], 3300)).toEqual([
      { renderedMs: 3300, ingestedMs: 100, updateGapMs: 1300, moveGapMs: 2300 },
    ])
  })

  it('starts fresh when a vehicle returns to the viewport', () => {
    const sample = createMarkerSampler()
    sample([marker('a', 't0', 24), marker('b', 't0', 25)], 0)
    sample([marker('b', 't1', 26)], 1000)
    const changes = sample([marker('a', 't2', 26), marker('b', 't2', 27)], 2500)
    expect(changes).toHaveLength(1)
    expect(changes[0].moveGapMs).toBe(1500)
  })
})
