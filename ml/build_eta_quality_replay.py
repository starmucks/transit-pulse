"""Prepare a small HSL online-quality replay from the archived holdout."""

import argparse
import bisect
import json
from pathlib import Path

from build_hsl_pilot import rows, stop_key
from eta_context import timestamp
from evaluate_hsl_baselines import load_json, load_snapshots


def build(holdout, replay, output, limit):
    examples = []
    seen = set()
    for row in rows(holdout / "rows.jsonl"):
        key = (*stop_key(row, row), row["vehicleId"])
        if row["feedId"] != "hsl" or row["role"] != "holdout" or key in seen:
            continue
        examples.append(row)
        seen.add(key)
        if len(examples) == limit:
            break
    if not examples:
        raise ValueError("No HSL holdout observations were found")

    events = {}
    for record in rows(replay / "arrivals.jsonl"):
        event = record["arrival"]
        identity = (*stop_key(event, event), event["vehicleId"])
        if identity in seen:
            events[identity, timestamp(event["at"])] = event
    summary = load_json(replay / "replay-summary.json")
    receipts, snapshots = load_snapshots(
        replay / "predictions.jsonl", {stop_key(row, row) for row in examples}, summary["counters"]["prediction_snapshot"]
    )
    with output.open("x", encoding="utf-8", newline="\n") as sink:
        for row in examples:
            key = stop_key(row, row)
            actual = events[(*key, row["vehicleId"]), timestamp(row["label"]["arrivedAt"])]
            forecast = None
            if row["officialEtaSeconds"] is not None:
                decision = timestamp(row["decisionAt"])
                index = bisect.bisect_right(receipts, decision) - 1
                estimate = snapshots[receipts[index]].get(key) if index >= 0 else None
                if estimate is None or estimate - decision.timestamp() != row["officialEtaSeconds"]:
                    raise ValueError("Official holdout forecast differs from the archived snapshot")
                forecast = {"receivedAt": receipts[index].isoformat(), "arrivalUnixSeconds": estimate}
            sink.write(json.dumps({"decisionAt": row["decisionAt"], "features": row["features"],
                                   "arrival": actual, "official": forecast}, allow_nan=False) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("holdout", type=Path)
    parser.add_argument("replay", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--limit", type=int, default=120)
    args = parser.parse_args()
    if args.limit < 1:
        parser.error("--limit must be positive")
    build(args.holdout, args.replay, args.output, args.limit)
