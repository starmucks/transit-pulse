import type { IncidentDto } from '../api/types'
import type { MessageKey } from '../i18n/messages'

type Translate = (key: MessageKey, vars?: Record<string, string | number>) => string

/** Public route labels for an incident, falling back to the GTFS route id. */
export function incidentRouteLabels(
  routeIds: readonly string[],
  shortNameById: ReadonlyMap<string, string>,
): string {
  return routeIds.map((routeId) => shortNameById.get(routeId) ?? routeId).join(', ')
}

/** Localized corridor title. Digitraffic announcement text stays in its own field. */
export function incidentTitle(
  incident: Pick<IncidentDto, 'routeIds'>,
  shortNameById: ReadonlyMap<string, string>,
  t: Translate,
): string {
  const routes = incidentRouteLabels(incident.routeIds, shortNameById)
  return routes ? t('incidents.corridorTitle', { routes }) : t('incidents.title')
}

/** Localized delay summary built from the detector numbers, not the stored English sentence. */
export function incidentSummary(
  incident: Pick<IncidentDto, 'meanDelaySec' | 'routeIds'>,
  t: Translate,
): string {
  return t('incidents.corridorSummary', {
    delay: Math.round(incident.meanDelaySec),
    count: incident.routeIds.length,
  })
}

/** Original Digitraffic title when confirmation replaced the generated corridor title. */
export function incidentAnnouncementTitle(
  incident: Pick<IncidentDto, 'title' | 'routeIds' | 'digitrafficMessageId'>,
): string | null {
  if (!incident.digitrafficMessageId) {
    return null
  }
  const generated = `Corridor delay on ${incident.routeIds.join(', ')}`
  return incident.title && incident.title !== generated ? incident.title : null
}

export function incidentStatusKey(status: string): MessageKey | null {
  if (status === 'confirmed') return 'incidents.status.confirmed'
  if (status === 'unconfirmed') return 'incidents.status.unconfirmed'
  if (status === 'candidate') return 'incidents.status.candidate'
  return null
}
