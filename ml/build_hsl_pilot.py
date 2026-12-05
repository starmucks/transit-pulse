"""Join the exported HSL replay progress to Processor arrival labels."""

import argparse
import json
import statistics
from collections import Counter, defaultdict
from datetime import datetime, timedelta
from pathlib import Path


HORIZON = timedelta(minutes=30)


def rows(path):
    with path.open(encoding="utf-8") as source:
        for line in source:
            yield json.loads(line)


def stop_key(trip, stop):
    return trip["tripId"], trip["serviceDate"], stop["stopId"], stop["stopSequence"]


def processor_arrivals(path):
    by_vehicle = defaultdict(set)
    by_stop = defaultdict(set)
    for row in rows(path):
        arrival = row["arrival"]
        when = datetime.fromisoformat(arrival["at"])
        available = datetime.fromisoformat(row["availableAt"])
        if when > available:
            # A clock-skewed observation cannot establish an arrival before the observation's own time.
            continue
        key = stop_key(arrival, arrival)
        vehicle = arrival["vehicleId"]
        by_vehicle[(*key, vehicle)].add(when)
        by_stop[key].add((vehicle, when))
    return by_vehicle, by_stop


def labeled_progress(progress, arrivals, counts):
    for row in progress:
        position = row["enriched"]["position"]
        schedule = row["enriched"]["schedule"]
        key = stop_key(schedule, schedule["nextStop"])
        decision = datetime.fromisoformat(row["decisionAt"])
        if datetime.fromisoformat(position["observedAt"]) > decision:
            raise ValueError("Position was observed after the decision")

        times = arrivals.get((*key, position["vehicleId"]), ())
        if not times:
            counts["no_processor_arrival"] += 1
        elif len(times) != 1:
            counts["ambiguous_processor_arrival"] += 1
        else:
            arrival, = times
            if not decision < arrival <= decision + HORIZON:
                counts["outside_forecast_horizon"] += 1
                continue
            counts["labeled"] += 1
            yield {
                **row,
                "label": {
                    "arrivedAt": arrival.isoformat(),
                    "etaSeconds": (arrival - decision).total_seconds(),
                },
            }


def label_progress(replay, output, arrivals):
    counts = Counter()
    with output.open("x", encoding="utf-8", newline="\n") as dataset:
        for row in labeled_progress(rows(replay), arrivals, counts):
            dataset.write(json.dumps(row, separators=(",", ":")) + "\n")
    return counts


def check_references(path, arrivals, start, end):
    references = defaultdict(set)
    for row in rows(path):
        stop = row["stop"]
        when = datetime.fromisoformat(row["observedAt"])
        if when <= datetime.fromisoformat(row["availableAt"]):
            references[(*stop_key(stop, stop), row["vehicleId"])].add(when)

    counts = Counter()
    absolute_errors = []
    signed_errors = []
    for key, times in arrivals.items():
        if not any(start <= when < end for when in times):
            continue
        counts["processor_keys"] += 1
        evidence = references.get(key, ())
        if len(times) != 1 or len(evidence) > 1:
            counts["ambiguous"] += 1
        elif not evidence:
            counts["missing_hfp_reference"] += 1
        else:
            actual, = times
            reference, = evidence
            delta = (actual - reference).total_seconds()
            signed_errors.append(delta)
            absolute_errors.append(abs(delta))
            counts["matched"] += 1
            counts["within_60_seconds"] += abs(delta) <= 60

    return {
        "counts": counts,
        "median_signed_seconds": statistics.median(signed_errors) if signed_errors else None,
        "median_absolute_seconds": statistics.median(absolute_errors) if absolute_errors else None,
        "p90_absolute_seconds": (
            statistics.quantiles(absolute_errors, n=10, method="inclusive")[-1]
            if len(absolute_errors) >= 2 else None
        ),
    }


def check_predictions(path, arrivals, start, end):
    counts = Counter()
    for row in rows(path):
        stop = row["stop"]
        available = datetime.fromisoformat(row["availableAt"])
        if not start <= available < end:
            continue
        counts["resolved_forecasts"] += 1
        times = arrivals.get(stop_key(stop, stop), ())
        if not times:
            counts["no_processor_arrival"] += 1
        elif len(times) != 1:
            counts["ambiguous_processor_arrival"] += 1
        else:
            (_, actual), = times
            if available < actual <= available + HORIZON:
                counts["with_future_arrival"] += 1
            else:
                counts["outside_forecast_horizon"] += 1
    return counts


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replay", type=Path, help="directory produced by ReplayEtaPilot")
    parser.add_argument("output", type=Path, help="new directory for the labeled dataset and summary")
    args = parser.parse_args()
    replay = args.replay
    summary = json.loads((replay / "replay-summary.json").read_text(encoding="utf-8"))
    start = datetime.fromisoformat(summary["decisionFrom"])
    end = datetime.fromisoformat(summary["decisionTo"])
    if datetime.fromisoformat(summary["to"]) < end + HORIZON:
        raise ValueError("The replay is missing trailing observations for the forecast horizon")
    args.output.mkdir()

    by_vehicle, by_stop = processor_arrivals(replay / "arrivals.jsonl")
    result = {
        "replay": summary,
        "examples": label_progress(replay / "progress.jsonl", args.output / "examples.jsonl", by_vehicle),
        "hfp_label_check": check_references(replay / "hfp-arrivals.jsonl", by_vehicle, start, end),
        "prediction_label_coverage": check_predictions(replay / "predictions.jsonl", by_stop, start, end),
    }
    if not result["examples"]["labeled"] or not result["hfp_label_check"]["counts"]["matched"]:
        raise ValueError("The pilot produced no labeled examples or no HFP matches")
    (args.output / "dataset-summary.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
