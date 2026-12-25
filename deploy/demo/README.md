# Demo compose

On-demand docker compose stack for the public-demo shape (ADR-0022).

- Runbook: [`docs/demo-compose.md`](../../docs/demo-compose.md)
- Public Timeweb session: [`docs/timeweb-demo.md`](../../docs/timeweb-demo.md)
- Default path: Ingestor **dual** mode starting from the **live** city feeds
- GTFS under `data/gtfs` is the current HSL, Entur and MBTA snapshot
- `prepare-golden.ps1` downloads those zips and fails if today is not covered
- Story replays stay in the web app at `?replay=eta`
- Do **not** run this on the phase-A collector VPS
