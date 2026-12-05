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

Archive coverage establishes input availability. [The next task](https://github.com/starmucks/transit-pulse/issues/138)
generates Processor arrival labels, measures ambiguous joins and checks them against HFP stop
events.
