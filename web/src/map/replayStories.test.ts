import { describe, expect, it } from 'vitest'
import { DEFAULT_STORY_ID, REPLAY_STORIES, storyById, storyIdFromSearch } from './replayStories'

describe('replay stories', () => {
  it('keeps the five checked-in trips in switcher order', () => {
    expect(REPLAY_STORIES.map((story) => story.storyId)).toEqual([
      'helsinki-bus-70',
      'helsinki-tram-7',
      'helsinki-bus-717',
      'boston-bus-9',
      'boston-bus-23',
    ])
  })

  it('falls back to the Helsinki bus when the story id is missing or unknown', () => {
    expect(storyById(null).storyId).toBe(DEFAULT_STORY_ID)
    expect(storyIdFromSearch('?replay=eta')).toBe(DEFAULT_STORY_ID)
    expect(storyIdFromSearch('?replay=eta&story=unknown')).toBe(DEFAULT_STORY_ID)
    expect(storyIdFromSearch('?replay=eta&story=boston-bus-9')).toBe('boston-bus-9')
  })
})
