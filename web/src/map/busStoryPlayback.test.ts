import { describe, expect, it } from 'vitest'
import {
  clampStorySpeed,
  filterStoryEvents,
  nextStopAt,
  positionAt,
  stepClock,
  storyStepTimes,
  visibleEvents,
  type StoryEvent,
  type StoryNextStop,
  type StoryPosition,
} from './busStoryPlayback'

const positions: StoryPosition[] = [
  { atMs: 0, lat: 60, lon: 25, delaySec: 12, speedMps: 7, bearing: 350 },
  { atMs: 1000, lat: 60.001, lon: 25.002, delaySec: 60, speedMps: 4, bearing: 10 },
]

const timeline: StoryNextStop[] = [
  { atMs: 200, stopId: 'a', name: 'Meripihkatie' },
  { atMs: 800, stopId: 'b', name: 'Pihlajamäki' },
]

const events: StoryEvent[] = [
  { atMs: 200, kind: 'status', ru: 'старт', en: 'start' },
  { atMs: 200, kind: 'see', ru: 'модель', en: 'model' },
  { atMs: 800, kind: 'arrival', ru: 'прибыл', en: 'arrived' },
]

describe('positionAt', () => {
  it('interpolates the point and keeps the earlier delay', () => {
    const mid = positionAt(positions, 500)
    expect(mid.lat).toBeCloseTo(60.0005)
    expect(mid.lon).toBeCloseTo(25.001)
    expect(mid.delaySec).toBe(12)
    expect(mid.bearing).toBeCloseTo(0)
  })

  it('clamps to the first and last samples', () => {
    expect(positionAt(positions, -10)).toEqual(positions[0])
    expect(positionAt(positions, 5000)).toEqual(positions[1])
  })
})

describe('nextStopAt', () => {
  it('keeps the first stop before its timestamp and then follows changes', () => {
    expect(nextStopAt(timeline, 0)?.stopId).toBe('a')
    expect(nextStopAt(timeline, 200)?.name).toBe('Meripihkatie')
    expect(nextStopAt(timeline, 800)?.stopId).toBe('b')
  })
})

describe('visibleEvents', () => {
  it('shows only lines at or before the clock', () => {
    expect(visibleEvents(events, 199)).toEqual([])
    expect(visibleEvents(events, 200)).toHaveLength(2)
    expect(visibleEvents(events, 800)).toHaveLength(3)
  })
})

describe('filterStoryEvents', () => {
  it('keeps only the kinds that stay switched on', () => {
    expect(filterStoryEvents(events, new Set(['status', 'arrival']))).toEqual([
      events[0],
      events[2],
    ])
    expect(filterStoryEvents(events, new Set())).toEqual([])
  })
})

describe('clampStorySpeed', () => {
  it('keeps the offered rates and falls back to 8×', () => {
    expect(clampStorySpeed(1)).toBe(1)
    expect(clampStorySpeed(16)).toBe(16)
    expect(clampStorySpeed(3)).toBe(8)
    expect(clampStorySpeed(32)).toBe(8)
  })
})

describe('story steps', () => {
  it('jumps between start, journal seconds and the end', () => {
    const steps = storyStepTimes(0, 1000, events)
    expect(steps).toEqual([0, 200, 800, 1000])
    expect(stepClock(steps, 0, 1)).toBe(200)
    expect(stepClock(steps, 200, 1)).toBe(800)
    expect(stepClock(steps, 800, -1)).toBe(200)
    expect(stepClock(steps, 1000, 1)).toBe(1000)
  })
})
