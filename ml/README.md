# ETA data

The archive manifest inventories hourly feed coverage and verifies the HSL pilot before the
dataset builder replays any positions. It reads a local archive with `COVERAGE.md`, `archive/`
and `gtfs/` at its root.

```powershell
python -m pip install pyarrow==25.0.1 tzdata==2026.6
python ml/archive_manifest.py <archive-home> > artifacts/stage6-archive-manifest.json
```

Save a copy of `COVERAGE.md` with the generated manifest. Pass `--coverage-report` with that copy
to reproduce the same hourly classification after the collector updates its report. The output
includes the report's SHA-256, per-feed grades and incomplete intervals, archived pilot input
filenames and the checked GTFS checksum.

The manifest uses the report's hourly grades and excludes whole UTC hours intersecting the
reviewed collector outages. Those intervals are pinned to the December 5 inventory. Weather
counts are presence checks. The HSL schedule check uses the feed's declared service dates and a
snapshot available by the decision hour. Snapshots without declared dates are listed separately.
The pilot also checks the receipt minute column in closed Parquet files before and after the
prediction window.

## Build the Helsinki replay dataset

With Docker running, replay the archive using its manifest and two new output directories.
The tool starts a temporary local TimescaleDB instance and uses the existing GTFS importer,
Ingestor position router and Processor partition state. It reads the archive across the
warm-up, decision and trailing windows specified in the manifest.

```powershell
dotnet run --project ml/ReplayEtaPilot -c Release -- <archive-home> <manifest> artifacts/hsl-replay
python ml/build_hsl_pilot.py artifacts/hsl-replay artifacts/hsl-dataset
```

`examples.jsonl` contains the first eligible progress observation per vehicle per receive minute,
with an arrival label for the next stop when the Processor found a unique future arrival
within 30 minutes. The decision time is the position's archived receive time. The observation
timestamp, route progress, stop sequence and scheduled service-day time are preserved.

`predictions.jsonl` contains resolved official forecasts keyed by trip, service date and stop
occurrence, with their archive receipt and feed timestamps. HSL start times past midnight
retain their original GTFS service date. A stop ID that appears more than once in a trip
needs a stop sequence to resolve. The replay and dataset summaries report the unresolved and
ambiguous joins, label coverage and timing agreement with HFP `ARR` stop-radius events.
These comparisons validate the labels used by the [baseline task](https://github.com/starmucks/transit-pulse/issues/139).
