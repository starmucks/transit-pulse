# Transit Pulse web

React + TypeScript + Vite live map (stage 3.6–3.7, 4.3). MapLibre GL JS **v5**
(`react-map-gl`) shows live vehicles over SignalR viewport deltas from
`TransitPulse.Api` (`/hubs/vehicles`, ADR-0017). When the viewport span exceeds
0.5°, Subscribe omits the bbox and the hub uses the city covering box so a
zoomed-out map is not limited to a downtown cluster. Marker colours encode delay; the
client drops deltas whose `generation` does not match the last `Subscribe`.
Marker shapes encode transit mode (bus, tram, metro) from the
active GTFS `route_type`. The vehicle card repeats that mode. Ferries and trains stay in
GTFS and Redis but are omitted from the live map. With nothing selected, a city snapshot
shows the city name, local time with UTC offset, live vehicles by remaining mode, boarding
stops, remaining routes, and a clickable incident count. The top bar between the side panels holds the city switcher and the Replay and
Status buttons. The left panel keeps the language switcher, and the Transit Pulse
underlined title opens the project repository. Helsinki chrome keeps the server clock; Bergen and Boston
replace the last map-frame stamp with a countdown to the next position poll. Legend rows for delay buckets
and modes are toggles that hide matching vehicles; the incident row stays informational.

**Status** opens `/status` in a separate tab and leaves the map subscribed.
The [service status page](../docs/demo-compose.md#public-service-status)
uses the same HTTP proxy as the map. It requires no telemetry backend.

The map includes:

- GTFS stop markers open a card with the next three upcoming GTFS calls and
  next-stop forecasts for Helsinki, Bergen and Boston, labelled by source and update time.
  Each nearby vehicle, arrival and observed event shows the vehicle id first and the
  route after it. The vehicle id opens that vehicle, eases the camera to it and
  highlights the marker the same way a map click does; the route opens route mode.
  An arrival keeps only the route when no nearby live vehicle is still serving that
  trip. The card also lists the last three observed arrivals and departures.
  Both sections refresh while open.
  When a live forecast expires, its matching timetable entry becomes visible if it is still upcoming.
  Clicking a stop highlights it on the map and eases the camera to that stop at a neighbourhood zoom.
- Vehicle click opens the **vehicle card**. The heading is the mode icon, mode
  name and vehicle id; below it the next scheduled stop from the live map payload
  is named and highlighted on the map. After the vehicle leaves the stop, the
  highlight moves to the following stop. The card refreshes the next-stop forecast
  every five seconds when the API model is enabled. It shows the model version and
  update time, and reports when a fresh ETA is unavailable.
  Clicking a vehicle, including a vehicle id on the stop card, eases the camera so
  that vehicle sits at the centre of the screen at a neighbourhood zoom.
  The selected marker keeps its delay colour and gains a gold ring, the same
  highlight colour as the next stop. From zoom 14 the map labels each marker
  with the same vehicle id as the card.
- A route link opens **route mode**: SignalR `Subscribe` with `routeId`,
  optional shape polyline, boarding stops of that route highlighted from
  `GET /api/v1/feeds/{feed}/routes/{id}/stops`, and punctuality from
  `GET /api/v1/feeds/{feed}/routes/{id}/punctuality`.
- Loading / empty / error copy in the panels (no silent failure).

Stage 4.3: city switcher for Helsinki (`hsl`), Bergen (`entur-sky`) and Boston
(`mbta`). Switching updates SignalR `Subscribe`, map centre, stop catalogue and
feed attribution. Deep-link with `?feed=mbta` (or `entur-sky`); default is `hsl`.

Stage 4.4: city punctuality panel (UTC day) from `GET /api/v1/feeds/{feed}/punctuality`
plus a three-city comparison table on the map when no stop/route panel is open.

Stage 5.6: the incident layer and operator panel share the selected city's active
incidents from `GET /api/v1/feeds/{feed}/incidents`, refreshed every 30 seconds
while the page is visible. With nothing selected, the city snapshot opens **Incidents**
and shows how many are active. Click a purple marker or a row in **Incidents** to open
the corridor, ease the camera to it beside the panel, and show the title, delay
summary and status in the selected language. A Digitraffic announcement title stays
in its original wording when Helsinki confirmation supplies one.

Stage 3.8: open the app with `?bench=1` to sample source→map latency
(`observedAt` → browser) on accepted SignalR updates. Method and numbers live in
`docs/benchmarks.md`.

### Measuring live source to browser

Open `?bench=1` before starting live ingestion. The panel retains the
latest 2,000 valid samples per segment. To measure a whole bounded window,
run this snippet once before traffic starts. It keeps only timestamps
from new observations in accepted updates. It excludes initial snapshots
and ends at SignalR receipt, before rendering.

```js
const live = []
const record = ({ detail }) => live.push(detail)
window.addEventListener('transitpulse:latency', record)
```

At the end of the window, run this in the same console. The filter
matches the live panel. Check the host clock against a time reference
before and after the run. Use the same host for browser and services.

```js
window.removeEventListener('transitpulse:latency', record)
function summarize(start, end = 'receivedMs') {
  const values = live.filter(s => Number.isFinite(s[start]) && Number.isFinite(s[end]))
    .map(s => s[end] - s[start])
    .filter(ms => ms >= 0 && ms <= 120000)
    .sort((a, b) => a - b)
  function percentile(p) {
    if (!values.length) return null
    const i = (values.length - 1) * p
    const lo = values[Math.floor(i)]
    return Math.round(lo + (values[Math.ceil(i)] - lo) * (i % 1))
  }
  return { count: values.length, excluded: live.length - values.length,
    p50Ms: percentile(0.5), p95Ms: percentile(0.95), p99Ms: percentile(0.99) }
}
console.table({
  sourceToBrowser: summarize('observedMs'),
  sourceToIngestor: summarize('observedMs', 'ingestedMs'),
  ingestorToBrowser: summarize('ingestedMs'),
  ingestorToRedis: summarize('ingestedMs', 'redisMs'),
  redisToSend: summarize('redisMs', 'sentMs'),
  sendToBrowser: summarize('sentMs'),
})
```

### Measuring scheduled replay to browser

For a paced archive run, open the live map with `?bench=1` before starting
Ingestor. The live panel excludes observations older than 120 seconds.
Capture the underlying accepted updates in the browser console instead.
This listener keeps timestamps only. Snapshots and repeated observations
do not produce samples.

```js
const samples = []
const collect = ({ detail }) => samples.push(detail)
window.addEventListener('transitpulse:latency', collect)
```

Wait for the Worker to catch up and the last deltas to arrive. Use the
same host clock for the browser and the services. Paste the Ingestor log
line containing `Replay clock: start=... first=... speed=...` when prompted.
`first` is the archived receive time of the first record across all feeds.
The speed must be positive. Speed zero has no replay schedule.

```js
window.removeEventListener('transitpulse:latency', collect)
const [, start, first, speed] = prompt('Replay clock line').match(
  /start=(\S+) first=(\S+) speed=(\S+)/,
)
const delays = samples
  .filter(s => s.ingestedMs !== null)
  .map(s => s.receivedMs - Date.parse(start) - (s.ingestedMs - Date.parse(first)) / Number(speed))
  .sort((a, b) => a - b)
function percentile(sorted, p) {
  if (!sorted.length) return null
  const i = (sorted.length - 1) * p
  const lo = sorted[Math.floor(i)]
  return lo + (sorted[Math.ceil(i)] - lo) * (i % 1)
}
console.table({ n: delays.length, missing: samples.length - delays.length,
  p50Ms: percentile(delays, 0.5), p95Ms: percentile(delays, 0.95) })
```

The start is the scheduled release of a record. The endpoint is the
browser's acceptance of a SignalR delta, before React and MapLibre paint.
`redisMs` marks the start of the Worker Redis write and `sentMs` marks
the API send. Optional timestamps are null when unavailable.

### Measuring marker cadence

Open `?bench=1&cadence=1` with a fixed camera and one feed. Before
starting replay, collect the changes in the browser console.

```js
const changes = []
const recordFrame = ({ detail }) => changes.push(...detail)
window.addEventListener('transitpulse:cadence', recordFrame)
```

After the final frames arrive, stop collection and use the `percentile`
function above to inspect the samples.

```js
window.removeEventListener('transitpulse:cadence', recordFrame)
const updates = changes.map(s => s.updateGapMs).sort((a, b) => a - b)
const moves = changes.flatMap(s => s.moveGapMs === null ? [] : [s.moveGapMs]).sort((a, b) => a - b)
console.table({ updates: updates.length, updateP95Ms: percentile(updates, 0.95),
  moves: moves.length, moveP95Ms: percentile(moves, 0.95) })
```

On MapLibre render events, the probe queries the vehicle circle layer.
The first sighting seeds each vehicle. Repeated frames, tile copies and
the first sighting after leaving the view contribute no intervals.
`updateGapMs` measures time between distinct observations of a marker.
`moveGapMs` measures time between changes of its rendered point, including
stops. The first movement has no prior movement to compare with.
`renderedMs` and `ingestedMs` can replace the browser receipt and archive
timestamps in the replay calculation above. The render event precedes
physical display. The extra layer query runs only with both flags enabled.

## ETA replay

Open **Replay** from the live map or add `?replay=eta` to the URL. **Live map**
on the replay page returns to the city map. The page opens paused at the start
of an archived trip on 2 December 2026. A dropdown chooses among five trips:
Helsinki bus 70, Helsinki tram 7, Helsinki bus 717, Boston bus 9 and Boston bus 23.
`?story=` keeps the selected trip in the URL.
The map keeps the live route styling: a green line, green stop dots and a gold
next stop. Two panels stay open. The player uses previous, play/pause and next controls, and the rate can be
set to ×1, ×2, ×4, ×8 or ×16.
The newest journal lines stay at the top. The coloured labels above the journal
toggle which message kinds stay visible. Step forward and back jump to the next
journal second, and every message that appears at that second is outlined. It records delay changes, the model inputs, the schedule-plus-delay
arithmetic and the official forecast. After an arrival it compares the forecasts
only when the model was closer than both baselines.

The replay uses the checked-in stories in [`web/src/map/stories`](src/map/stories).
Run `npm run dev` from `web/` and open `http://localhost:5173/?replay=eta`.
The replay needs only Vite and uses the same OpenFreeMap basemap as the live
view. See the [held-out comparison](../docs/stages/stage-6.md#published-helsinki-holdout-results)
for aggregate model quality.

To rebuild the fixtures, use the local archive hours, the matching GTFS zips,
the holdout progress and arrival exports, the holdout rows and the
`eta-lgbm-v2` model:

```powershell
$env:PYTHONPATH = "artifacts/stage6-preflight/inventory-dependencies;artifacts/stage6-preflight/model-dependencies;ml"
python ml/build_replay_stories.py
```

MapLibre **v6** is not used yet: under Vite its separate ESM worker fails to fetch
vector tiles (blank map). Stay on `maplibre-gl@5` until a verified `setWorkerUrl`
setup lands.

This app is separate from `tools/map-spot-check` (offline stage-2 acceptance).

## Run with Aspire (preferred)

From the repository root, with Docker and user-secrets already set:

```powershell
dotnet run --project src/TransitPulse.AppHost
```

The AppHost starts the API and a Vite resource (`web`). Open the `web` endpoint
from the Aspire dashboard. Vite proxies `/api`, `/hubs`, `/health` and `/openapi`
to the API (including WebSockets), so the browser stays same-origin and needs no
CORS.

## Dev pair without Aspire Vite

With the API already listening (e.g. Aspire without the frontend, or a direct API
run):

```powershell
cd web
$env:VITE_API_PROXY = "http://localhost:<api-port>"
npm install
npm run dev
```

Then open the Vite URL (default `http://localhost:5173`).

## Production-shaped static build

```powershell
cd web
npm ci
npm run build
```

Output is `web/dist/`. Serve that folder with Caddy (stage 3.9) or any static host
that forwards `/api` and `/hubs` (WebSocket) to the API. Relative hub URL
`/hubs/vehicles` keeps the same origin.

`npm run preview` also proxies `/api` and `/hubs` when `VITE_API_PROXY` (or Aspire
env) is set — same as `dev`. Without a proxy target, SignalR will not reach the API.

## Attribution

Attribution in the map footer follows the selected feed (see `docs/data-sources.md`):
HSL CC BY 4.0, Entur NLOD, MassDOT/MBTA (not affiliated). Map tiles OpenFreeMap /
OpenStreetMap contributors.
