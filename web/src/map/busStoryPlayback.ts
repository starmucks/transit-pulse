/** One archived vehicle sample used by the Helsinki bus story. */
export type StoryPosition = {
  atMs: number
  lat: number
  lon: number
  delaySec: number | null
  speedMps: number | null
  bearing: number | null
}

/** Next-stop change recorded along the story clock. */
export type StoryNextStop = {
  atMs: number
  stopId: string
  name: string
}

/** Journal line that becomes visible when the story clock reaches `atMs`. */
export type StoryEventKind = 'status' | 'see' | 'schedule' | 'forecast' | 'arrival' | 'compare'

export type StoryEvent = {
  atMs: number
  kind: StoryEventKind
  ru: string
  en: string
}

function lerp(start: number, end: number, t: number): number {
  return start + (end - start) * t
}

function lerpBearing(start: number | null, end: number | null, t: number): number | null {
  if (start === null) {
    return end
  }
  if (end === null) {
    return start
  }
  const delta = ((end - start + 540) % 360) - 180
  return (start + delta * t + 360) % 360
}

/**
 * Interpolates the vehicle between archived samples.
 * Delay and speed stay on the latest sample at or before the clock so the
 * icon colour does not jump ahead of the recorded observation.
 */
export function positionAt(positions: readonly StoryPosition[], atMs: number): StoryPosition {
  if (positions.length === 0) {
    throw new Error('Story positions are empty')
  }
  if (atMs <= positions[0].atMs) {
    return positions[0]
  }
  const last = positions[positions.length - 1]
  if (atMs >= last.atMs) {
    return last
  }
  let index = 1
  while (index < positions.length && positions[index].atMs < atMs) {
    index += 1
  }
  const previous = positions[index - 1]
  const next = positions[index]
  const span = next.atMs - previous.atMs
  const t = span <= 0 ? 1 : (atMs - previous.atMs) / span
  return {
    atMs,
    lat: lerp(previous.lat, next.lat, t),
    lon: lerp(previous.lon, next.lon, t),
    delaySec: previous.delaySec,
    speedMps: previous.speedMps,
    bearing: lerpBearing(previous.bearing, next.bearing, t),
  }
}

/** Latest next stop whose change time is at or before the story clock. */
export function nextStopAt(timeline: readonly StoryNextStop[], atMs: number): StoryNextStop | null {
  let current: StoryNextStop | null = null
  for (const item of timeline) {
    if (item.atMs > atMs) {
      break
    }
    current = item
  }
  return current ?? timeline[0] ?? null
}

/** Journal lines whose timestamps have been reached. */
export function visibleEvents(events: readonly StoryEvent[], atMs: number): StoryEvent[] {
  return events.filter((event) => event.atMs <= atMs)
}

/** Keeps journal lines whose kind is currently switched on. */
export function filterStoryEvents(
  events: readonly StoryEvent[],
  enabledKinds: ReadonlySet<StoryEventKind>,
): StoryEvent[] {
  return events.filter((event) => enabledKinds.has(event.kind))
}

/** Playback rates offered by the story player, from real time to a short demo pass. */
export const STORY_PLAYBACK_SPEEDS = [1, 2, 4, 8, 16] as const

export type StoryPlaybackSpeed = (typeof STORY_PLAYBACK_SPEEDS)[number]

/** Keeps a requested rate inside the player range. Unknown values fall back to 8×. */
export function clampStorySpeed(speed: number): StoryPlaybackSpeed {
  return STORY_PLAYBACK_SPEEDS.includes(speed as StoryPlaybackSpeed)
    ? (speed as StoryPlaybackSpeed)
    : 8
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(max, Math.max(min, value))
}

/** Ordered pause points: story start, each journal time, then the end. */
export function storyStepTimes(
  startMs: number,
  endMs: number,
  events: readonly StoryEvent[],
): number[] {
  const times = new Set<number>([startMs, endMs])
  for (const event of events) {
    times.add(clamp(event.atMs, startMs, endMs))
  }
  return [...times].sort((a, b) => a - b)
}

/** Moves the clock to the previous or next journal second. */
export function stepClock(steps: readonly number[], clockMs: number, direction: -1 | 1): number {
  if (steps.length === 0) {
    return clockMs
  }
  if (direction > 0) {
    return steps.find((step) => step > clockMs) ?? steps[steps.length - 1]
  }
  for (let index = steps.length - 1; index >= 0; index -= 1) {
    if (steps[index] < clockMs) {
      return steps[index]
    }
  }
  return steps[0]
}
