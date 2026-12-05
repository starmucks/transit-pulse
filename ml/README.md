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

## Compare the Helsinki baselines

```powershell
python ml/evaluate_hsl_baselines.py artifacts/stage6-archive-manifest.json artifacts/hsl-replay artifacts/hsl-dataset artifacts/hsl-baselines.json
python -m unittest discover -s ml -p test_hsl_baselines.py
```

The schedule baseline adds the Processor's current delay to the scheduled GTFS arrival.
The official baseline looks up the stop occurrence in the latest full HSL Trip Updates
snapshot received by the decision time. An absent stop, conflicting predictions in that
snapshot or an ambiguous arrival target leaves the official estimate unavailable. The pilot
export must represent all archived snapshots in the replay so a snapshot cannot be skipped.
Both MAEs use the same paired examples. The report also shows each baseline's availability
on all eligible examples and breaks down the results by observed time to arrival.

The [frozen split](hsl_evaluation_split.json) pins the coverage report, exact eligible hours
and UTC boundaries. Weeks 1–3 are for development and model selection. Week 4 is reserved for
final evaluation. The scheduled start of a trip instance assigns its split, including trips
starting after local midnight. The observation, decision, arrival and label receipt must fit
inside that split's eligible hours. Official snapshots must also come from the same split
and have uninterrupted coverage through the decision. The November 26 pilot contributes
development examples.

## Build shared ETA features

The [versioned feature schema](eta_feature_schema.json) defines the ordered fields, units
and null behavior shared by Helsinki (`hsl`), Bergen (`entur-sky`) and Boston (`mbta`).
Use the corresponding city ID in both commands below. The archive inventory flag adds
the Bergen and Boston position pilots to the original Helsinki window.

```powershell
python ml/archive_manifest.py <archive-home> --coverage-report <saved-report> --shared-feature-pilots > artifacts/shared-eta-pilots.json
dotnet run --project ml/ReplayEtaPilot -c Release -- <archive-home> artifacts/shared-eta-pilots.json artifacts/bergen-replay entur-sky
python ml/build_eta_features.py <archive-home> entur-sky artifacts/bergen-replay artifacts/bergen-features
python -m unittest discover -s ml
```

`features.jsonl` contains model inputs and a separate next-stop arrival label for each
eligible observation. Motion and neighbor features use eligible sampled positions
known by the decision, including other positions received at the same instant.
The neighbor search uses city, scheduled route and direction, a 1 km surface radius
and a 120-second observation limit. Zero neighbors means the supplied replay contained
no eligible neighbor. Weather comes from the city's archived current-weather record
when both its observation and capture times are at or before the decision.

Optional `--calendar` accepts archived JSONL context snapshots with `feedId`, `kind`,
`availableAt`, `validFrom`, `validTo` and `value`. Supply capture timestamps with explicit
UTC offsets and use half-open validity intervals. For `public_holiday`, `value` is a boolean
covering the local date. For `active_city_events`, it is a nonnegative city-wide count
for the stated interval. Leave the input absent when no contemporaneous archive is available.
