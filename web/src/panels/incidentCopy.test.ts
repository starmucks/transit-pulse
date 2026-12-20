import { describe, expect, it } from 'vitest'
import { translate } from '../i18n/messages'
import {
  incidentAnnouncementTitle,
  incidentRouteLabels,
  incidentStatusKey,
  incidentSummary,
  incidentTitle,
} from './incidentCopy'

const routes = new Map([
  ['1009', '9'],
  ['1007', '7'],
])

describe('incidentCopy', () => {
  it('builds a Russian corridor title from public route numbers', () => {
    const t = (key: Parameters<typeof translate>[1], vars?: Record<string, string | number>) =>
      translate('ru', key, vars)
    expect(incidentRouteLabels(['1009', '1007'], routes)).toBe('9, 7')
    expect(incidentTitle({ routeIds: ['1009', '1007'] }, routes, t)).toBe('Задержка на маршрутах 9, 7')
    expect(incidentSummary({ meanDelaySec: 240.4, routeIds: ['1009', '1007'] }, t)).toBe(
      'Среднее опоздание 240 с на 2 маршрутах.',
    )
  })

  it('keeps a Digitraffic announcement title and translates candidate status', () => {
    expect(
      incidentAnnouncementTitle({
        title: 'Onnettomuus',
        routeIds: ['1009', '1007'],
        digitrafficMessageId: 'GUID1',
      }),
    ).toBe('Onnettomuus')
    expect(
      incidentAnnouncementTitle({
        title: 'Corridor delay on 1009, 1007',
        routeIds: ['1009', '1007'],
        digitrafficMessageId: 'GUID1',
      }),
    ).toBeNull()
    expect(incidentStatusKey('candidate')).toBe('incidents.status.candidate')
  })
})
