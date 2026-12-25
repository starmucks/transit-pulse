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

## Reproduce the LightGBM experiment

The experiment uses fixed archive windows from all four weeks of the frozen split.
It fits candidate configurations on weeks 1–2, selects by MAE on week 3 and then
refits on weeks 1–3. Week 4 is scored with the selected configuration.
Bergen appears only in week 4 and tests transfer to a held-out city.

With Python 3.13, the .NET SDK, Docker and `protoc` available, generate the Python
GTFS-RT types from the repository schema. On Windows, the .NET restore already
provides `protoc.exe` under the Grpc.Tools package's `tools/windows_x64` directory.
Set `$archiveHome`, `$coverageReport` and `$inventory` to the archive root, the saved
December 5 coverage report and the original archive manifest.

```powershell
python -m pip install -r ml/requirements-eta-experiment.txt
$work = 'artifacts/eta-experiment'
New-Item -ItemType Directory -Path "$work/proto","$work/replays","$work/datasets"
$protoRoot = 'src/TransitPulse.Ingestor/Feeds/GtfsRt'
protoc "--proto_path=$protoRoot" "--python_out=$work/proto" "$protoRoot/gtfs-realtime.proto"
$env:PYTHONPATH = (Resolve-Path "$work/proto").Path
python ml/prepare_eta_experiment.py $archiveHome $coverageReport $inventory "$work/plan"
$plan = Get-Content -Raw "$work/plan/plan.json" | ConvertFrom-Json
foreach ($window in $plan.windows.PSObject.Properties) {
    $name = $window.Name
    dotnet run --project ml/ReplayEtaPilot -c Release -- $archiveHome "$work/plan/$name.json" "$work/replays/$name" $window.Value.feed
    if ($LASTEXITCODE -ne 0) { throw "Replay failed for $name" }
    python ml/build_eta_experiment_rows.py $archiveHome $inventory "$work/plan/plan.json" $name "$work/replays" "$work/datasets"
    if ($LASTEXITCODE -ne 0) { throw "Dataset build failed for $name" }
}
python ml/train_eta_model.py "$work/plan/plan.json" "$work/datasets" "$work/model"
```

The lookups use full Trip Updates snapshots for Helsinki and Boston and the latest
complete trip version received through Bergen SIRI ET. Bergen versions expire
after three minutes. The model, schedule plus delay and official forecast are
scored together only where all three are present. `evaluation.json` reports
availability on all eligible rows, alongside MAE and the share under 60 seconds
of absolute error by city, mode and horizon. `model_all` scores the model on
every labeled holdout row, including rows where a baseline is missing.

## Train the three-city model

`eta-lgbm-v1` remains the first published Helsinki experiment. A separate plan trains
`eta-lgbm-v2` on the same frozen split, with Boston and Bergen development hours
added and Bergen no longer reserved as a held-out city. The served bundle and its
held-out comparison are recorded in the [v2 holdout](../docs/benchmarks.md#eta-holdout-for-eta-lgbm-v2).
Pass `--cities` to the planner, then reuse the replay and training commands above
with the new plan.
The December 2 holdouts stay in place, and December 1 plus December 4 add
Boston and Bergen evaluation hours where the archive coverage is complete.
Boston tuning uses November 23 and 24. November 26 is Thanksgiving in the
United States, and the November 27 replay still has about half as many
arrivals as the earlier weekday mornings. Bergen labels use the Processor's
Entur stop gap of 60 seconds; Helsinki and Boston keep the 30-second default.

```powershell
python ml/prepare_eta_experiment.py $archiveHome $coverageReport $inventory "$work/plan" --cities
```

`model.txt` is the native LightGBM model. It emits seconds to arrival, floored at
zero by the evaluator. Save it with `feature-schema.json` and `training-manifest.json`,
which record the feature order, selected hyperparameters and input checksums.

## Export and verify ONNX

```powershell
python -m pip install -r ml/requirements-eta-onnx.txt
python ml/export_eta_onnx.py artifacts/eta-experiment/model artifacts/eta-experiment/datasets artifacts/eta-onnx
dotnet run --project ml/VerifyEtaOnnx -c Release -- artifacts/eta-onnx
```

Keep `model.onnx`, `feature-schema.json`, `training-manifest.json` and
`onnx-manifest.json` together. The manifest records model and schema versions and
SHA-256 checksums. The graph takes a `double[N, 22]` tensor in schema order and
returns a `double[N, 1]` tensor of nonnegative ETA seconds. Boolean features use
0 or 1. Optional nulls become NaN. The tree graph preserves double-precision
thresholds and LightGBM's missing-value branch rules. [ONNX TreeEnsemble](https://onnx.ai/onnx/operators/onnx_aionnxml_TreeEnsemble.html) · [LightGBM tree rules](https://github.com/lightgbm-org/LightGBM/blob/v4.6.0/include/LightGBM/tree.h)

The export verifies Python ONNX Runtime predictions against native LightGBM and
writes shared fixtures. The .NET verifier independently encodes the input objects,
matches every vector element and checks each CPU prediction within **0.000001 s**
of LightGBM. The fixtures cover all holdout rows and include synthetic cases with
complete inputs, missing inputs, boolean values and numerical split boundaries.

## Replay the API quality comparison

Use the Helsinki holdout exports from the training experiment and the verified ONNX
bundle. The test records the forecasts through the API and then writes the archived
Processor arrivals before reading the quality report. Postgres runs in a temporary
Docker container.

```powershell
python ml/build_eta_quality_replay.py artifacts/eta-experiment/datasets/helsinki-holdout artifacts/eta-experiment/replays/helsinki-holdout artifacts/eta-quality-replay.jsonl
$env:ETA_QUALITY_REPLAY_FIXTURE = (Resolve-Path 'artifacts/eta-quality-replay.jsonl').Path
$env:ETA_QUALITY_REPLAY_BUNDLE = (Resolve-Path 'artifacts/eta-onnx').Path
$env:ETA_QUALITY_REPLAY_REPORT = Join-Path $PWD 'artifacts/eta-quality-report.json'
dotnet test --project tests/TransitPulse.Integration.Tests -c Release -- --filter-class '*EtaQualityReplayTests'
```

The [map replay](../web/README.md#eta-replay) plays five archived trips from
`ml/build_replay_stories.py`. Each fixture keeps the route shape, trip stops,
archived positions and the journal lines for that trip.
