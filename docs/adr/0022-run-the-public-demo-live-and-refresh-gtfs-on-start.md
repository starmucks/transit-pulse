# 0022. Run the public demo live and refresh GTFS on start

- **Status:** Accepted
- **Date:** 2026-12-25

## Context

[ADR-0016](0016-run-the-public-demo-on-demand-with-archive-replay.md) kept the public compose session on demand and made archive replay of 2026-11-04 14:00–15:00 UTC the default path. That hour ended after about six minutes at ×10, Redis keys expired, and the map went empty. Live feeds on the same host then showed Helsinki, Bergen and Boston. Next stops and `eta-lgbm-v2` forecasts need a GTFS calendar that covers today: the baked MBTA zip ended on 2026-12-12, and Boston cards had no next stop on 2026-12-25. The five trip stories now play in the web app at `?replay=eta` and do not use Ingestor.

## Decision

The public demo and the local demo compose stack show the live map. Ingestor stays in `dual` mode so a session does not write a new raw archive, starts from live feeds, and leaves the source switch off. Bake and every session start download the current HSL, Entur and MBTA GTFS zips and refuse to start when any feed has no service on today's local date. The story replays stay in the browser.

## Alternatives considered

- **Keep golden-hour replay as the default.** It does not need the city brokers, but the public map then depends on a finished recording and hides live next stops after the hour ends.
- **Ship one pinned GTFS set in the image.** Start stays short, but a zip that expires between sessions silently drops next stops and forecasts.
- **Run Ingestor in `full` mode.** That matches local Aspire collection, but the demo host would write Parquet for every session.

## Consequences

- A session needs outbound access to the three live feeds and to the GTFS download URLs. A broker or download failure is visible on start or on the map.
- Start waits for the GTFS download and the calendar check. An old zip that still covers today may be kept if a download fails; a zip that does not cover today stops the session.
- The saved image still holds the stack. Start copies the current payload, clears demo volumes, refreshes GTFS and starts live.
- ADR-0016 still records the end of the always-on collector. Its default replay path is replaced by this decision.
