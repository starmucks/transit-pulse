"""Compare schedule-plus-delay and official HSL on paired pilot examples."""

import argparse
import bisect
import hashlib
import json
import math
from collections import Counter, defaultdict
from datetime import date, datetime, timedelta
from pathlib import Path
from zoneinfo import ZoneInfo

from build_hsl_pilot import rows, stop_key
from evaluation_split import load_splits, select_split, service_time, trip_start


HORIZONS = ((120, "0–2 min"), (300, "2–5 min"), (600, "5–10 min"), (1200, "10–20 min"))
MAX_HORIZON = 1800


def load_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def horizon(seconds):
    if not 0 < seconds <= MAX_HORIZON:
        raise ValueError(f"Arrival is outside the evaluation horizon: {seconds} seconds")
    return next((name for limit, name in HORIZONS if seconds < limit), "20–30 min")


def load_arrival_receipts(path):
    receipts = {}
    for row in rows(path):
        arrival = row["arrival"]
        when = datetime.fromisoformat(arrival["at"])
        available = datetime.fromisoformat(row["availableAt"])
        if when <= available:
            identity = (*stop_key(arrival, arrival), arrival["vehicleId"], when)
            receipts[identity] = min(receipts.get(identity, available), available)
    return receipts


def ambiguous_targets(arrival_receipts):
    # HSL forecasts identify a scheduled stop occurrence without the replay vehicle ID.
    counts = Counter(identity[:4] for identity in arrival_receipts)
    return {key for key, count in counts.items() if count > 1}


def eligible_examples(path, receipts, splits, zone):
    selected = []
    starts = {}
    excluded = 0
    for row in rows(path):
        enriched = row["enriched"]
        position, schedule = enriched["position"], enriched["schedule"]
        stop = schedule["nextStop"]
        key = stop_key(schedule, stop)
        trip = position["feedId"], *key[:2]
        day = date.fromisoformat(schedule["serviceDate"])
        started = trip_start(position["tripId"], day, zone)
        if starts.setdefault(trip, started) != started:
            raise ValueError(f"Conflicting scheduled starts for {trip}")

        observed = datetime.fromisoformat(position["observedAt"])
        decision = datetime.fromisoformat(row["decisionAt"])
        arrival = datetime.fromisoformat(row["label"]["arrivedAt"])
        available = receipts.get((*key, position["vehicleId"], arrival))
        if available is None:
            raise ValueError("A label has no replay arrival receipt")
        split = select_split(splits, started, observed, decision, arrival, available)
        if split is None:
            excluded += 1
            continue

        scheduled = None
        if (seconds := stop["arrivalSeconds"]) is not None and (delay := enriched["delaySec"]) is not None:
            scheduled = service_time(day, seconds, zone) + timedelta(seconds=delay)
        group = horizon((arrival - decision).total_seconds())
        selected.append((split, key, decision, arrival, scheduled, group))
    return selected, excluded


def load_snapshots(path, needed_stops, expected_count):
    snapshots = defaultdict(dict)
    for row in rows(path):
        received = datetime.fromisoformat(row["availableAt"])
        publication = row["publishedUnixSeconds"]
        if publication > received.timestamp():
            raise ValueError("Official publication timestamp exceeds the archive receipt time")
        snapshot = snapshots[received]
        identity = stop_key(row["stop"], row["stop"])
        if identity in needed_stops:
            predicted = row["predictedUnixSeconds"]
            if snapshot.setdefault(identity, predicted) != predicted:
                # Conflicting predictions in one full snapshot have no unique official ETA.
                snapshot[identity] = None

    if len(snapshots) != expected_count:
        raise ValueError("The forecast export must represent every full snapshot in the replay")
    return sorted(snapshots), snapshots


def official_at(decision, key, receipts, snapshots, coverage):
    index = bisect.bisect_right(receipts, decision) - 1
    if index < 0:
        return None
    received = receipts[index]
    return snapshots[received].get(key) if coverage.covers(received, decision) else None


def score(examples, receipts, snapshots, splits):
    groups = defaultdict(list)
    for split, key, decision, arrival, scheduled, group in examples:
        official = official_at(decision, key, receipts, snapshots, splits[split])
        official_error = abs(official - arrival.timestamp()) if official is not None else None
        scheduled_error = abs((scheduled - arrival).total_seconds()) if scheduled is not None else None
        groups[split, "overall"].append((scheduled_error, official_error))
        groups[split, group].append((scheduled_error, official_error))

    return {
        split: {
            group: summarize(groups[split, group])
            for group in ("overall", *(name for _, name in HORIZONS), "20–30 min")
        }
        for split in ("train_candidate", "holdout_candidate")
    }


def summarize(errors):
    eligible = len(errors)
    paired = [(schedule, official) for schedule, official in errors if schedule is not None and official is not None]
    return {
        "eligible": eligible,
        "schedule_plus_delay_available": sum(schedule is not None for schedule, _ in errors),
        "official_hsl_available": sum(official is not None for _, official in errors),
        "paired": len(paired),
        "schedule_plus_delay_paired_mae_seconds": math.fsum(schedule for schedule, _ in paired) / len(paired) if paired else None,
        "official_hsl_paired_mae_seconds": math.fsum(official for _, official in paired) / len(paired) if paired else None,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inventory", type=Path, help="frozen archive manifest from archive_manifest.py")
    parser.add_argument("replay", type=Path, help="directory produced by ReplayEtaPilot")
    parser.add_argument("dataset", type=Path, help="directory produced by build_hsl_pilot.py")
    parser.add_argument("output", type=Path, help="new JSON report path")
    args = parser.parse_args()
    frozen_path = Path(__file__).with_name("hsl_evaluation_split.json")
    inventory = load_json(args.inventory)
    splits = load_splits(load_json(frozen_path), inventory)
    replay_path = args.replay / "replay-summary.json"
    replay = load_json(replay_path)
    if load_json(args.dataset / "dataset-summary.json")["replay"] != replay:
        raise ValueError("The dataset and forecast exports are from different replays")
    pilot = inventory["hsl_pilot"]
    if any(
        datetime.fromisoformat(replay[field]) != datetime.fromisoformat(pilot[expected])
        for field, expected in (("from", "read_from"), ("to", "read_to_exclusive"),
                                ("decisionFrom", "decision_from"), ("decisionTo", "decision_to_exclusive"))
    ) or pilot["gtfs"] != replay["gtfs"]:
        raise ValueError("The replay is outside the pinned HSL pilot")

    arrivals = args.replay / "arrivals.jsonl"
    predictions = args.replay / "predictions.jsonl"
    examples = args.dataset / "examples.jsonl"
    arrival_receipts = load_arrival_receipts(arrivals)
    eligible, excluded = eligible_examples(examples, arrival_receipts, splits, ZoneInfo("Europe/Helsinki"))
    ambiguous = ambiguous_targets(arrival_receipts)
    targets = {row[1] for row in eligible} - ambiguous
    receipts, snapshots = load_snapshots(predictions, targets, replay["counters"]["prediction_snapshot"])
    metrics = score(eligible, receipts, snapshots, splits)
    if not metrics["train_candidate"]["overall"]["paired"]:
        raise ValueError("No pilot examples had both baseline predictions")
    report = {
        "input_sha256": {
            "frozen_split": sha256(frozen_path),
            "archive_inventory": sha256(args.inventory),
            "replay_summary": sha256(replay_path),
            "arrivals": sha256(arrivals),
            "official_predictions": sha256(predictions),
            "examples": sha256(examples),
        },
        "split_rejected_examples": excluded,
        "examples_with_ambiguous_official_target": sum(row[1] in ambiguous for row in eligible),
        "evaluation": metrics,
    }
    with args.output.open("x", encoding="utf-8", newline="\n") as output:
        json.dump(report, output, indent=2, ensure_ascii=False)
        output.write("\n")


if __name__ == "__main__":
    main()
