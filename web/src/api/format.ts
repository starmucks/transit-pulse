import { localeTag, translate } from '../i18n/messages'
import { DEFAULT_LOCALE, type Locale } from '../i18n/types'

/** Formats an ISO instant as local HH:MM:SS for panels. */
export function formatClock(iso: string, locale: Locale = DEFAULT_LOCALE): string {
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) {
    return '—'
  }
  return date.toLocaleTimeString(localeTag(locale), {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
  })
}

/** Formats a millisecond instant as HH:MM:SS in UTC (panels that show server clocks). */
export function formatUtcClock(ms: number, locale: Locale = DEFAULT_LOCALE): string {
  if (!Number.isFinite(ms)) {
    return '—'
  }
  return new Date(ms).toLocaleTimeString(localeTag(locale), {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
    timeZone: 'UTC',
  })
}

/** HH:MM:SS in `timeZone` plus that zone's UTC offset, e.g. `09:22:05 UTC+2`. */
export function formatClockInTimeZone(
  ms: number,
  timeZone: string,
  locale: Locale = DEFAULT_LOCALE,
): string {
  if (!Number.isFinite(ms)) {
    return '—'
  }
  const date = new Date(ms)
  const clock = date.toLocaleTimeString(localeTag(locale), {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
    timeZone,
  })
  return `${clock} ${formatUtcOffsetInTimeZone(date, timeZone)}`
}

/** UTC offset of an IANA timezone at `date`, e.g. `UTC+2` or `UTC−5`. */
export function formatUtcOffsetInTimeZone(date: Date, timeZone: string): string {
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone,
    timeZoneName: 'longOffset',
    hour: 'numeric',
  }).formatToParts(date)
  const raw = parts.find((part) => part.type === 'timeZoneName')?.value ?? 'GMT'
  const match = raw.match(/GMT([+-])(\d{1,2})(?::(\d{2}))?/)
  if (!match) {
    return 'UTC+0'
  }
  const sign = match[1] === '-' ? '−' : '+'
  const hours = Number(match[2])
  const minutes = Number(match[3] ?? '0')
  return minutes === 0
    ? `UTC${sign}${hours}`
    : `UTC${sign}${hours}:${String(minutes).padStart(2, '0')}`
}

/** Local HH:MM:SS plus an explicit UTC offset, e.g. `10:31:05 UTC+3`. */
export function formatClockWithUtcOffset(ms: number, locale: Locale = DEFAULT_LOCALE): string {
  if (!Number.isFinite(ms)) {
    return '—'
  }
  const date = new Date(ms)
  const clock = date.toLocaleTimeString(localeTag(locale), {
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hour12: false,
  })
  return `${clock} ${formatUtcOffsetLabel(date)}`
}

/** Browser timezone offset for `date`, e.g. `UTC+3` or `UTC-5:30`. */
export function formatUtcOffsetLabel(date: Date = new Date()): string {
  // getTimezoneOffset: minutes to add to local to get UTC (opposite of the usual "UTC+").
  const offsetMin = -date.getTimezoneOffset()
  const sign = offsetMin >= 0 ? '+' : '−'
  const abs = Math.abs(offsetMin)
  const hours = Math.floor(abs / 60)
  const minutes = abs % 60
  return minutes === 0 ? `UTC${sign}${hours}` : `UTC${sign}${hours}:${String(minutes).padStart(2, '0')}`
}

/** Formats schedule delay for the panel (null → unknown). */
export function formatDelay(delaySec: number | null, locale: Locale = DEFAULT_LOCALE): string {
  if (delaySec === null) {
    return translate(locale, 'delay.unknown')
  }
  if (delaySec === 0) {
    return translate(locale, 'delay.onTime')
  }
  // Sub-minute values would round to "+0 mins" — show seconds instead.
  if (Math.abs(delaySec) < 60) {
    const unit = translate(locale, 'delay.sec')
    return delaySec > 0 ? `+${delaySec} ${unit}` : `−${Math.abs(delaySec)} ${unit}`
  }
  const minutes = Math.round(Math.abs(delaySec) / 60)
  const unit =
    locale === 'en' && minutes === 1
      ? translate(locale, 'delay.min')
      : translate(locale, 'delay.mins')
  return delaySec > 0 ? `+${minutes} ${unit}` : `−${minutes} ${unit}`
}

/**
 * On-time share as a percentage string.
 * Em dash when there are no arrivals, or when average delay is null (no delay samples —
 * on-time would read as a misleading 0%).
 */
export function formatOnTimeShare(
  onTime: number,
  arrivals: number,
  avgArrivalDelaySec?: number | null,
): string {
  if (arrivals <= 0) {
    return '—'
  }
  // Explicit null = no delay samples in the rollup (do not show a fake 0%).
  if (avgArrivalDelaySec === null) {
    return '—'
  }
  return `${Math.round((onTime / arrivals) * 100)}%`
}

/** Average delay for the punctuality panel. */
export function formatAvgDelay(avgSec: number | null, locale: Locale = DEFAULT_LOCALE): string {
  if (avgSec === null) {
    return '—'
  }
  return formatDelay(Math.round(avgSec), locale)
}
