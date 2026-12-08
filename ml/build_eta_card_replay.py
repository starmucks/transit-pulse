"""Export the first comparable Helsinki holdout forecast for the map replay."""

import argparse
import csv
import io
import json
from pathlib import Path
from zipfile import ZipFile

from build_hsl_pilot import rows
from eta_context import timestamp
from evaluate_hsl_baselines import load_json, sha256


def gtfs_row(archive, table, column, value):
    with archive.open(table) as source:
        return next(row for row in csv.DictReader(io.TextIOWrapper(source, encoding="utf-8-sig"))
                    if row[column] == value)


def build(quality_replay, bundle, dataset_summary, gtfs_path):
    manifest = load_json(bundle / "onnx-manifest.json")
    parity_path = bundle / "parity-fixtures.jsonl"
    if sha256(parity_path) != manifest["sha256"]["parity-fixtures.jsonl"]:
        raise ValueError("The forecast parity fixture differs from its manifest")
    if sha256(gtfs_path) != load_json(dataset_summary)["window"]["pilot"]["gtfs"]["sha256"]:
        raise ValueError("GTFS differs from the holdout snapshot")

    sample = next(row for row in rows(quality_replay)
                  if row["official"] is not None
                  and row["features"]["scheduled_arrival_in_s"] is not None
                  and row["features"]["current_delay_s"] is not None)
    parity, = (row for row in rows(parity_path)
               if row["id"].startswith("helsinki-holdout/") and row["features"] == sample["features"])
    decision = timestamp(sample["decisionAt"])
    arrival = sample["arrival"]
    official = sample["official"]
    observed = timestamp(arrival["at"])
    if arrival["feedId"] != "hsl" or not timestamp(official["receivedAt"]) <= decision < observed:
        raise ValueError("The forecast and arrival must belong to the Helsinki replay clock")

    features = sample["features"]
    with ZipFile(gtfs_path) as gtfs:
        stop = gtfs_row(gtfs, "stops.txt", "stop_id", arrival["stopId"])
        route = gtfs_row(gtfs, "routes.txt", "route_id", arrival["routeId"])
    decision_ms = round(decision.timestamp() * 1000)
    return {
        "vehicleId": arrival["vehicleId"],
        "route": route["route_short_name"] or arrival["routeId"],
        "position": {"latitude": features["latitude_deg"], "longitude": features["longitude_deg"]},
        "stop": {"name": stop["stop_name"], "latitude": float(stop["stop_lat"]), "longitude": float(stop["stop_lon"])},
        "decisionAt": decision_ms,
        "observedAt": round(observed.timestamp() * 1000),
        "modelVersion": manifest["model_version"],
        "modelArrival": decision_ms + round(parity["expected_eta_seconds"] * 1000),
        "scheduleAndDelayArrival": decision_ms + round(
            (features["scheduled_arrival_in_s"] + features["current_delay_s"]) * 1000),
        "officialArrival": round(official["arrivalUnixSeconds"] * 1000),
        "officialReceivedAt": round(timestamp(official["receivedAt"]).timestamp() * 1000),
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("quality_replay", "bundle", "dataset_summary", "gtfs", "output"):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    data = build(args.quality_replay, args.bundle, args.dataset_summary, args.gtfs)
    with args.output.open("x", encoding="utf-8", newline="\n") as output:
        json.dump(data, output, ensure_ascii=False, indent=2, allow_nan=False)
        output.write("\n")
