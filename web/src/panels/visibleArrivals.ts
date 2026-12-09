import type { StopArrival } from '../api/realtime'

/** Revert expired model rows to their matching timetable entries on the same board. */
export function visibleArrivals(rows: StopArrival[], asOf: number): StopArrival[] {
  const upcoming: StopArrival[] = []
  for (const row of rows) {
    const stillUpcoming = Date.parse(row.arrivalAt) >= asOf
    const stillFresh = row.validUntil === null || Date.parse(row.validUntil) > asOf
    if (stillUpcoming && stillFresh) {
      upcoming.push(row)
    } else if (row.scheduleFallback && Date.parse(row.scheduleFallback.arrivalAt) >= asOf) {
      upcoming.push({
        ...row,
        ...row.scheduleFallback,
        source: 'schedule',
        validUntil: null,
        modelVersion: null,
        scheduleFallback: null,
      })
    }
  }

  return upcoming.sort((left, right) => Date.parse(left.arrivalAt) - Date.parse(right.arrivalAt))
}
