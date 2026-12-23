# Demo compose (stage 3.9)

On-demand docker compose stack for the public-demo shape (ADR-0016).

- Runbook: [`docs/demo-compose.md`](../../docs/demo-compose.md)
- Public Timeweb session: [`docs/timeweb-demo.md`](../../docs/timeweb-demo.md)
- Default path: Ingestor **dual** mode starting in **replay** of the three-city
  golden hour (`2026-11-04` 14:00–15:00 UTC: HSL tram 9 archive slice + Entur + MBTA)
- GTFS under `data/gtfs` is **full** (all HSL routes) so **Live** catalogue matches MQTT
- `prepare-golden.ps1` needs the local `D:\TransitPulse` archive/GTFS mirror
- Do **not** run this on the phase-A collector VPS
