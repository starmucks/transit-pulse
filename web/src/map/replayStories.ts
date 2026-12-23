import bostonBus23 from './stories/boston-bus-23.json'
import bostonBus9 from './stories/boston-bus-9.json'
import helsinkiBus70 from './stories/helsinki-bus-70.json'
import helsinkiBus717 from './stories/helsinki-bus-717.json'
import helsinkiTram7 from './stories/helsinki-tram-7.json'
import type { StoryEvent, StoryNextStop, StoryPosition } from './busStoryPlayback'
import type { VehicleMode } from './routeMode'

/** One archived trip that the replay page can play. */
export type ReplayStory = {
  storyId: string
  feedId: string
  mode: VehicleMode
  labelRu: string
  labelEn: string
  timeZone: string
  routeShortName: string
  vehicleId: string
  headsign: string
  modelVersion: string
  playbackSpeed: number
  startMs: number
  endMs: number
  shape: [number, number][]
  stops: Array<{ stopId: string; name: string; lat: number; lon: number; sequence: number }>
  positions: StoryPosition[]
  nextStops: StoryNextStop[]
  events: StoryEvent[]
}

/** Checked-in replay stories, in switcher order. The first story is the default. */
export const REPLAY_STORIES: readonly ReplayStory[] = [
  helsinkiBus70 as ReplayStory,
  helsinkiTram7 as ReplayStory,
  helsinkiBus717 as ReplayStory,
  bostonBus9 as ReplayStory,
  bostonBus23 as ReplayStory,
]

export const DEFAULT_STORY_ID = REPLAY_STORIES[0]!.storyId

/** Resolve `?story=` to a checked-in replay. Unknown ids fall back to the Helsinki bus. */
export function storyById(storyId: string | null | undefined): ReplayStory {
  return REPLAY_STORIES.find((story) => story.storyId === storyId) ?? REPLAY_STORIES[0]!
}

/** Read `?story=` from the current URL. */
export function storyIdFromSearch(search: string): string {
  return storyById(new URLSearchParams(search).get('story')).storyId
}
