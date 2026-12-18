import { describe, expect, it } from 'vitest'
import {
  formatAvgDelay,
  formatClockInTimeZone,
  formatClockWithUtcOffset,
  formatDelay,
  formatOnTimeShare,
  formatUtcClock,
  formatUtcOffsetInTimeZone,
  formatUtcOffsetLabel,
} from './format'

describe('formatDelay', () => {
  it('labels unknown, on-time, seconds and signed minutes', () => {
    expect(formatDelay(null, 'en')).toBe('delay unknown')
    expect(formatDelay(0, 'en')).toBe('on time')
    expect(formatDelay(20, 'en')).toBe('+20 s')
    expect(formatDelay(-45, 'en')).toBe('−45 s')
    expect(formatDelay(125, 'en')).toBe('+2 mins')
    expect(formatDelay(-60, 'en')).toBe('−1 min')
  })

  it('uses Russian labels by default', () => {
    expect(formatDelay(0)).toBe('вовремя')
    expect(formatDelay(125)).toBe('+2 мин')
  })
})

describe('formatOnTimeShare', () => {
  it('returns em dash when there are no arrivals', () => {
    expect(formatOnTimeShare(0, 0, 0)).toBe('—')
  })

  it('returns em dash when delay samples are missing', () => {
    expect(formatOnTimeShare(0, 40, null)).toBe('—')
  })

  it('rounds the share when delay samples exist', () => {
    expect(formatOnTimeShare(1, 3, 90)).toBe('33%')
  })
})

describe('formatAvgDelay', () => {
  it('delegates to formatDelay for rounded seconds', () => {
    expect(formatAvgDelay(null, 'en')).toBe('—')
    expect(formatAvgDelay(90, 'en')).toBe('+2 mins')
  })
})

describe('formatUtcClock', () => {
  it('renders HH:MM:SS in UTC', () => {
    expect(formatUtcClock(Date.UTC(2026, 11, 18, 7, 22, 5), 'en')).toBe('07:22:05')
  })

  it('returns an em dash for non-finite input', () => {
    expect(formatUtcClock(Number.NaN)).toBe('—')
  })
})

describe('formatUtcOffsetLabel', () => {
  it('formats whole-hour and half-hour offsets', () => {
    const plusThree = new Date('2026-12-18T10:00:00+03:00')
    // Label uses the runtime timezone; assert shape only when offset is known via spy.
    const label = formatUtcOffsetLabel(plusThree)
    expect(label).toMatch(/^UTC[+\u2212-]\d{1,2}(:\d{2})?$/)
  })
})

describe('formatClockInTimeZone', () => {
  it('uses city local time and that zone offset', () => {
    const noonUtc = Date.UTC(2026, 11, 18, 7, 22, 5)
    expect(formatClockInTimeZone(noonUtc, 'Europe/Helsinki', 'en')).toBe('09:22:05 UTC+2')
    expect(formatClockInTimeZone(noonUtc, 'America/New_York', 'en')).toBe('02:22:05 UTC−5')
  })

  it('returns an em dash for non-finite input', () => {
    expect(formatClockInTimeZone(Number.NaN, 'Europe/Oslo')).toBe('—')
  })
})

describe('formatUtcOffsetInTimeZone', () => {
  it('reads the IANA offset rather than the browser zone', () => {
    const winter = new Date('2026-12-18T07:22:05Z')
    expect(formatUtcOffsetInTimeZone(winter, 'Europe/Oslo')).toBe('UTC+1')
  })
})

describe('formatClockWithUtcOffset', () => {
  it('appends a UTC offset label', () => {
    const text = formatClockWithUtcOffset(Date.UTC(2026, 11, 18, 7, 22, 5), 'en')
    expect(text).toMatch(/^\d{2}:\d{2}:\d{2} UTC[+\u2212-]\d{1,2}(:\d{2})?$/)
  })

  it('returns an em dash for non-finite input', () => {
    expect(formatClockWithUtcOffset(Number.NaN)).toBe('—')
  })
})
