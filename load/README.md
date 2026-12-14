# Map and API load

Use k6 1.4.2 with a local [demo stack](../docs/demo-compose.md). Wait for
the HSL schedule to load and start the run while vehicles are moving in
central Helsinki. Keep the replay active throughout the run. The committed
tram fixture can exercise the protocol. It has much less traffic than the
full HSL archive used for the [measurements](../docs/benchmarks.md#map-and-api-load).

From the repository root in PowerShell, run one 30-second step.

```powershell
k6 run --no-usage-report -e BASE_URL=http://127.0.0.1:8080 -e MAPS=10 -e READERS=3 load/map.js
```

Use the origin without a trailing slash. The default is the local demo
with one map and one API reader. Set both counts to positive integers.
For the direct API baseline, point the origin at Kestrel. To save raw
metrics locally, add `--summary-export results.local.json` before the script.

Set `VIEWPORTS` to an integer from 1 to `MAPS` to vary how many Redis
queries the subscriptions can share. To run ten maps per box, use

```powershell
k6 run --no-usage-report -e MAPS=60 -e READERS=20 -e VIEWPORTS=6 load/map.js
```

- Each map opens one WebSocket, performs the SignalR JSON handshake and
  calls `Subscribe` with the Helsinki viewport used in the browser benchmark
  by default. With multiple boxes, the script distributes sockets round-robin
  across equally spaced longitude shifts from -0.01 to +0.01 degrees.
  All boxes overlap and keep the original width and height.
  It sends a ping every ten seconds. This bypasses HTTP negotiation,
  rendering and reconnects. Only nonempty `vehicleDelta` messages matching
  the acknowledged generation count.
- Each independent reader cycles through route 1009 shapes, stop 1020453
  events since the archive start and HSL incidents. Each response must be
  a JSON array with status 200. Empty lists are valid. Readers wait one
  second after each response, so throughput falls as requests slow down.
- The run fails on failed checks, failed HTTP requests or missing map
  sessions. Each socket must receive a matching nonempty update within
  ten seconds of connection start, with no gaps above ten seconds through
  the end of the session. This guard catches frozen streams in the busy
  replay viewport. A quiet viewport can fail it too. Check replay progress
  before interpreting a failure as saturation.

`map_first_ms` measures connection start to first matching update.
`map_gap_ms` pools intervals between matching updates on each socket.
A gap includes periods without changes. `map_frames` counts those updates
across clients. `api_read_ms` measures HTTP send, wait and receive time.
The `api_shapes_ms`, `api_events_ms` and `api_incidents_ms` trends split
the same HTTP samples by endpoint. These timings exclude source age and browser rendering. Keep the
subscription count separate from the number of HTTP readers.
