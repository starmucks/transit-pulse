"""Build split-checked ETA training and evaluation rows for one pinned replay."""

import argparse
import csv
import io
import json
import zipfile
from collections import Counter, defaultdict
from datetime import date, timedelta
from pathlib import Path
from zoneinfo import ZoneInfo

from build_eta_features import feature_rows
from build_hsl_pilot import processor_arrivals, rows, stop_key
from eta_context import CITIES, load_weather, timestamp
from evaluate_hsl_baselines import (
    ambiguous_targets, load_arrival_receipts, load_json, load_snapshots, official_at, sha256,
)
from evaluation_split import load_splits, select_split, service_time
from official_eta import archive_records, entur_versions, mbta_snapshots, versioned_lookup


def gtfs_time(text):
    hours, minutes, seconds = map(int, text.split(":"))
    return hours * 3600 + minutes * 60 + seconds


def transport_mode(code):
    standard = {
        0: "tram", 1: "metro", 2: "rail", 3: "bus", 4: "ferry",
        5: "cable_tram", 6: "aerial_lift", 7: "funicular", 11: "trolleybus", 12: "monorail",
    }
    extended = {1: "rail", 2: "coach", 3: "rail", 4: "metro", 7: "bus", 8: "trolleybus", 9: "tram", 10: "ferry"}
    return standard.get(code, extended.get(code // 100, f"gtfs_{code}"))


def static_schedule(path, needed):
    with zipfile.ZipFile(path) as archive:
        with archive.open("routes.txt") as stream:
            modes = {
                row["route_id"]: transport_mode(int(row["route_type"]))
                for row in csv.DictReader(io.TextIOWrapper(stream, encoding="utf-8-sig"))
            }
        with archive.open("trips.txt") as stream:
            trip_modes = {
                row["trip_id"]: modes[row["route_id"]]
                for row in csv.DictReader(io.TextIOWrapper(stream, encoding="utf-8-sig"))
                if row["trip_id"] in needed
            }
        with archive.open("stop_times.txt") as stream:
            source = csv.reader(io.TextIOWrapper(stream, encoding="utf-8-sig"))
            header = next(source)
            trip_index, stop_index, sequence_index, departure_index = (
                header.index(field) for field in ("trip_id", "stop_id", "stop_sequence", "departure_time")
            )
            stops = defaultdict(list)
            first = {}
            for row in source:
                trip = row[trip_index]
                if trip not in needed:
                    continue
                order = int(row[sequence_index])
                stops[trip].append((row[stop_index], order))
                if trip not in first or order < first[trip][0]:
                    first[trip] = order, row[departure_index]
    return trip_modes, stops, {trip: gtfs_time(value) for trip, (_, value) in first.items() if value}


def training_role(splits, starts, observed, decision, arrival, receipt):
    selected = select_split(splits, starts, observed, decision, arrival, receipt)
    if selected == "holdout_candidate":
        return "holdout"
    if selected is None:
        return None
    boundary = splits["train_candidate"].end - timedelta(weeks=1)
    if max(starts, receipt) < boundary:
        return "fit"
    if min(starts, observed) >= boundary:
        return "tune"
    return None


def archived_official(root, plan, replay, targets, calls):
    feed, pilot = plan["feed"], plan["pilot"]
    if feed == "hsl":
        summary = load_json(replay / "replay-summary.json")
        receipts, snapshots = load_snapshots(replay / "predictions.jsonl", targets, summary["counters"]["prediction_snapshot"])
        return lambda when, key, coverage: official_at(when, key, receipts, snapshots, coverage)

    raw_feed = plan["separate_forecast"]
    records = archive_records(
        root, pilot["feeds"][raw_feed]["files"], timestamp(pilot["read_from"]), timestamp(pilot["decision_to_exclusive"])
    )
    if feed == "mbta":
        snapshots = mbta_snapshots(records, targets, calls)
        receipts = sorted(snapshots)
        return lambda when, key, coverage: official_at(when, key, receipts, snapshots, coverage)

    versions = {trip: (sorted(entries), entries) for trip, entries in entur_versions(records, targets, calls).items()}
    return lambda when, key, coverage: versioned_lookup(versions, when, key, coverage)


def verify_replay(window, replay_summary):
    pilot = window["pilot"]
    edges = {"from": "read_from", "to": "read_to_exclusive", "decisionFrom": "decision_from", "decisionTo": "decision_to_exclusive"}
    if any(timestamp(replay_summary[key]) != timestamp(pilot[value]) for key, value in edges.items()):
        raise ValueError("The replay is outside its experiment window")
    if pilot["gtfs"] != replay_summary["gtfs"]:
        raise ValueError("The replay uses a different GTFS snapshot")


def build(root, inventory, window, replay, output, train_cities=None):
    splits = load_splits(load_json(Path(__file__).with_name("hsl_evaluation_split.json")), inventory)
    feed, pilot = window["feed"], window["pilot"]
    verify_replay(window, load_json(replay / "replay-summary.json"))
    snapshot = root / pilot["gtfs"]["path"]
    if sha256(snapshot) != pilot["gtfs"]["sha256"]:
        raise ValueError("The archived GTFS checksum has changed")
    zone = ZoneInfo(CITIES[feed][0])
    start, end = (timestamp(pilot[name]) for name in ("decision_from", "decision_to_exclusive"))
    progress_path, arrivals_path = replay / "progress.jsonl", replay / "arrivals.jsonl"
    progress = list(rows(progress_path))
    sources = {}
    for row in progress:
        position = row["enriched"]["position"]
        when = timestamp(row["decisionAt"])
        if position["feedId"] != feed or not start <= when < end:
            raise ValueError("Progress does not match the selected city and decision window")
        sources[position["vehicleId"], row["decisionAt"]] = timestamp(position["observedAt"])
    labels, _ = processor_arrivals(arrivals_path)
    receipts = load_arrival_receipts(arrivals_path)
    counts = Counter()
    weather = load_weather(root, feed, start, end)
    examples = list(feature_rows(progress, labels, weather, {}, zone, counts))
    modes, calls, starts = static_schedule(snapshot, {row["tripId"] for row in examples})
    ambiguous = ambiguous_targets(receipts)
    targets = {stop_key(row, row) for row in examples} - ambiguous
    official = archived_official(root, window, replay, targets, calls)
    output.mkdir()

    roles = Counter()
    with (output / "rows.jsonl").open("x", encoding="utf-8", newline="\n") as dataset:
        for row in examples:
            key = stop_key(row, row)
            decision = timestamp(row["decisionAt"])
            actual = timestamp(row["label"]["arrivedAt"])
            received = receipts[(*key, row["vehicleId"], actual)]
            seconds = starts.get(row["tripId"])
            if seconds is None:
                roles["missing_start"] += 1
                continue
            starts_at = service_time(date.fromisoformat(row["serviceDate"]), seconds, zone)
            observed = sources[row["vehicleId"], row["decisionAt"]]
            role = training_role(splits, starts_at, observed, decision, actual, received)
            if role is None:
                roles["excluded_by_split"] += 1
                continue
            if feed == "entur-sky" and role != "holdout" and (train_cities is None or feed not in train_cities):
                raise ValueError("The held-out city cannot contribute development rows")
            split = splits["holdout_candidate" if role == "holdout" else "train_candidate"]
            prediction = official(decision, key, split) if key in targets else None
            roles[role] += 1
            row.update(
                role=role,
                mode=modes[row["tripId"]],
                officialEtaSeconds=prediction - decision.timestamp() if prediction is not None else None,
            )
            dataset.write(json.dumps(row, separators=(",", ":"), allow_nan=False) + "\n")
    if not any(roles[name] for name in ("fit", "tune", "holdout")):
        raise ValueError("No experiment examples in this replay")
    summary = {
        "window": window,
        "labels": counts,
        "roles": roles,
        "replay_sha256": {name: sha256(replay / name) for name in ("progress.jsonl", "arrivals.jsonl", "predictions.jsonl")},
        "dataset_sha256": sha256(output / "rows.jsonl"),
    }
    (output / "data-summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
    print(output.name, dict(roles))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive_home", type=Path)
    parser.add_argument("inventory", type=Path)
    parser.add_argument("plan", type=Path)
    parser.add_argument("window")
    parser.add_argument("replays", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    plan = load_json(args.plan)
    window = plan["windows"][args.window]
    build(
        args.archive_home, load_json(args.inventory), window, args.replays / args.window, args.output / args.window,
        plan.get("train_cities"),
    )
