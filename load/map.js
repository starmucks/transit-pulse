import { check, sleep } from 'k6'
import exec from 'k6/execution'
import http from 'k6/http'
import ws from 'k6/ws'
import { Counter, Trend } from 'k6/metrics'

const base = __ENV.BASE_URL || 'http://127.0.0.1:8080'
const maps = Number(__ENV.MAPS || 1)
const readers = Number(__ENV.READERS || 1)
const viewports = Number(__ENV.VIEWPORTS || 1)
if (!Number.isInteger(maps) || maps < 1 || !Number.isInteger(viewports) || viewports < 1 || viewports > maps) {
  throw new Error('MAPS and VIEWPORTS must be positive integers with VIEWPORTS <= MAPS')
}
const seconds = 30
const separator = '\x1e'
const sessions = new Counter('map_sessions')
const frames = new Counter('map_frames')
const first = new Trend('map_first_ms', true)
const gaps = new Trend('map_gap_ms', true)
const api = new Trend('api_read_ms', true)

export const options = {
  scenarios: {
    map: { executor: 'per-vu-iterations', exec: 'map', vus: maps, iterations: 1, maxDuration: '45s' },
    api: { executor: 'constant-vus', exec: 'read', vus: readers, duration: seconds + 's', gracefulStop: '6s' },
  },
  summaryTrendStats: ['med', 'p(95)', 'p(99)', 'max'],
  thresholds: {
    checks: ['rate==1'],
    map_sessions: ['count==' + maps],
    http_req_failed: ['rate==0'],
  },
}

const paths = [
  ['routes/1009/shapes', new Trend('api_shapes_ms', true)],
  ['stops/1020453/events?since=2026-11-04T06:00:00Z', new Trend('api_events_ms', true)],
  ['incidents', new Trend('api_incidents_ms', true)],
]

export function read() {
  const [path, latency] = paths[(__VU + __ITER) % paths.length]
  const response = http.get(base + '/api/v1/feeds/hsl/' + path, { timeout: '5s', redirects: 0 })
  api.add(response.timings.duration)
  latency.add(response.timings.duration)
  check(response, { 'API returned a JSON list': r => {
    try {
      return r.status === 200 && Array.isArray(r.json())
    } catch {
      return false
    }
  } })
  sleep(1)
}

export function map() {
  // One iteration per socket. API VU IDs do not affect the distribution.
  const slot = exec.scenario.iterationInTest % viewports
  const offset = viewports === 1 ? 0 : 0.01 * (2 * slot / (viewports - 1) - 1)
  const start = Date.now()
  let handshake = false
  let generation = null
  let previous = null
  let longestSilence = 0
  let completed = false
  let failed = false

  const response = ws.connect(base.replace(/^http/, 'ws') + '/hubs/vehicles', {}, socket => {
    const send = message => socket.send(JSON.stringify(message) + separator)
    socket.on('open', () => send({ protocol: 'json', version: 1 }))
    socket.on('error', () => { failed = true })
    socket.setInterval(() => send({ type: 6 }), 10000)
    socket.setTimeout(() => {
      longestSilence = Math.max(longestSilence, Date.now() - (previous ?? start))
      completed = true
      socket.close()
    }, seconds * 1000)

    socket.on('message', data => {
      // SignalR can pack multiple record-separated JSON messages in one WebSocket frame.
      for (const record of data.split(separator)) {
        if (!record) continue
        const msg = JSON.parse(record)
        if (msg.error || msg.type === 7) {
          failed = true
          socket.close()
          return
        }
        if (!handshake) {
          handshake = true
          send({ type: 1, invocationId: '1', target: 'Subscribe',
            arguments: ['hsl', 24.89318 + offset, 60.15613, 24.98882 + offset, 60.18586, null] })
        } else if (msg.type === 3 && msg.invocationId === '1') {
          generation = msg.result
        } else if (msg.type === 1 && msg.target === 'vehicleDelta') {
          const delta = msg.arguments[0]
          if (!Number.isInteger(generation) || delta.generation !== generation) continue
          if (!(delta.added.length + delta.updated.length + delta.removed.length)) continue
          const now = Date.now()
          if (previous === null) first.add(now - start)
          else gaps.add(now - previous)
          longestSilence = Math.max(longestSilence, now - (previous ?? start))
          previous = now
          frames.add(1)
        }
      }
    })
  })

  sessions.add(1)
  check(response, {
    'WebSocket upgraded': r => r && r.status === 101,
    'Subscribe acknowledged': () => Number.isInteger(generation) && generation > 0,
    'Matching delta received': () => previous !== null,
    'No update gap above 10s': () => longestSilence <= 10000,
    'Session stayed open': () => completed && !failed,
  })
}
