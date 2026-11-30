import { describe, expect, it } from 'vitest'
import { cityByFeedId, DEFAULT_FEED_ID, feedIdFromSearch } from './cities'

describe('cityByFeedId', () => {
  it('returns Helsinki by default', () => {
    expect(cityByFeedId(undefined).feedId).toBe(DEFAULT_FEED_ID)
    expect(cityByFeedId('').feedId).toBe('hsl')
  })

  it('matches known feeds case-insensitively', () => {
    expect(cityByFeedId('MBTA').feedId).toBe('mbta')
    expect(cityByFeedId('entur-sky').label).toBe('Bergen')
  })

  it('falls back for unknown feeds', () => {
    expect(cityByFeedId('unknown').feedId).toBe('hsl')
  })
})

describe('feedIdFromSearch', () => {
  it('reads ?feed= and ignores junk', () => {
    expect(feedIdFromSearch('?feed=mbta')).toBe('mbta')
    expect(feedIdFromSearch('?feed=nope&x=1')).toBe('hsl')
    expect(feedIdFromSearch('')).toBe('hsl')
  })
})
