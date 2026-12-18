/** GTFS stop from the catalogue API. */
export type StopDto = {
  stopId: string
  name: string | null
  lat: number
  lon: number
  locationType: number
  parentStation: string | null
}

/** GTFS route from the catalogue API. */
export type RouteDto = {
  routeId: string
  shortName: string | null
  longName: string | null
  routeType: number
}

/** One vertex of a route shape. */
export type ShapePointDto = {
  lat: number
  lon: number
}

/** One GTFS shape polyline. */
export type RouteShapeDto = {
  shapeId: string
  points: ShapePointDto[]
}

/** Observed stop event (not a schedule ETA). */
export type StopEventDto = {
  id: string
  vehicleId: string
  tripId: string
  routeId: string
  directionId: number
  serviceDate: string
  stopId: string
  stopSequence: number
  kind: string
  at: string
  delaySec: number | null
}

/** City-scale live snapshot for the unselected map panel. */
export type FeedSnapshotDto = {
  vehicles: number
  bus: number
  tram: number
  metro: number
  stops: number
  routes: number
}

/** One UTC day of route punctuality from the CAGG. */
export type RoutePunctualityDto = {
  day: string
  arrivals: number
  onTimeArrivals: number
  avgArrivalDelaySec: number | null
  onTimeEarlySec: number
  onTimeLateSec: number
}

/** One UTC day of feed-level punctuality (sum of route CAGG rows). */
export type FeedPunctualityDto = {
  day: string
  feedId: string
  arrivals: number
  onTimeArrivals: number
  avgArrivalDelaySec: number | null
  onTimeEarlySec: number
  onTimeLateSec: number
}

/** Active corridor incident with a map centroid. */
export type IncidentDto = {
  id: string
  status: 'candidate' | 'confirmed' | 'unconfirmed'
  lon: number
  lat: number
  startedAt: string
  updatedAt: string
  title: string
  summary: string
  digitrafficMessageId: string | null
  meanDelaySec: number
  routeIds: string[]
}
