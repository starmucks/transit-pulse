import { describe, expect, it } from 'vitest'
import { delayBand } from './delayBand'

describe('delayBand', () => {
  it('matches the map colour thresholds', () => {
    expect(delayBand(null)).toBe('onTime')
    expect(delayBand(undefined)).toBe('onTime')
    expect(delayBand(-40)).toBe('onTime')
    expect(delayBand(60)).toBe('onTime')
    expect(delayBand(61)).toBe('delayed')
    expect(delayBand(180)).toBe('delayed')
    expect(delayBand(181)).toBe('late')
  })
})
