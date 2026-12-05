"""Build versioned next-stop ETA features from a Processor archive replay."""

import argparse
import json
import math
import statistics
from collections import Counter, defaultdict
from dataclasses import dataclass
from datetime import date, datetime, timedelta
from pathlib import Path
from zoneinfo import ZoneInfo

from build_hsl_pilot import labeled_progress, processor_arrivals, rows
from eta_context import CITIES, context_features, load_calendar, load_weather, timestamp
from evaluation_split import service_time


NEIGHBOR_RADIUS_M = 1000
NEIGHBOR_MAX_AGE = timedelta(seconds=120)


@dataclass(frozen=True)
class Sample:
    position: dict
    schedule: dict
    observed: datetime
    available: datetime
    decision: datetime

    @classmethod
    def from_row(cls, row):
        position = row["enriched"]["position"]
        decision = timestamp(row["decisionAt"])
        observed = timestamp(position["observedAt"])
        received = timestamp(position["ingestedAt"]) if position.get("ingestedAt") else decision
        return cls(position, row["enriched"]["schedule"], observed, max(decision, received, observed), decision)

    @property
    def vehicle(self):
        return self.position["feedId"], self.position["vehicleId"]

    @property
    def route(self):
        return self.position["feedId"], self.schedule["routeId"], self.schedule["directionId"]


def distance_m(a, b):
    lat_a, lat_b = (math.radians(p["lat"]) for p in (a, b))
    dlon = math.radians(a["lon"] - b["lon"])
    chord = math.sin((lat_a - lat_b) / 2) ** 2 + math.cos(lat_a) * math.cos(lat_b) * math.sin(dlon / 2) ** 2
    return 2 * 6_371_008.8 * math.asin(math.sqrt(min(1, chord)))


class Neighbors:
    def __init__(self, progress):
        self.pending = iter(sorted(progress, key=lambda sample: sample.available))
        self.next = next(self.pending, None)
        self.latest = {}
        self.motion = {}
        self.routes = defaultdict(dict)
        self.last_decision = None

    def at(self, target):
        decision = target.decision
        if self.last_decision is not None and decision < self.last_decision:
            raise ValueError("Neighbor lookups must move forward in decision time")
        self.last_decision = decision
        while self.next is not None and self.next.available <= decision:
            sample = self.next
            self.next = next(self.pending, None)
            previous = self.latest.get(sample.vehicle)
            if previous is not None:
                if sample.observed <= previous.observed:
                    continue
                del self.routes[previous.route][sample.vehicle]
            self.motion[sample.vehicle] = measured_motion(sample, previous)
            self.routes[sample.route][sample.vehicle] = sample
            self.latest[sample.vehicle] = sample

        nearby = []
        for vehicle, sample in self.routes.get(target.route, {}).items():
            if vehicle == target.vehicle or decision - sample.observed > NEIGHBOR_MAX_AGE:
                continue
            distance = distance_m(target.position, sample.position)
            if distance <= NEIGHBOR_RADIUS_M:
                nearby.append((distance, sample.position, self.motion[vehicle]))

        speeds = [pos["speedMps"] if pos.get("speedMps") is not None else motion for _, pos, motion in nearby]
        speeds = [speed for speed in speeds if speed is not None]
        delays = [pos["delaySec"] for _, pos, _ in nearby if pos.get("delaySec") is not None]
        current = self.latest.get(target.vehicle)
        return {
            "measured_motion_mps": self.motion[target.vehicle] if current == target else None,
            "nearby_vehicle_count": len(nearby),
            "nearest_vehicle_distance_m": min((distance for distance, _, _ in nearby), default=None),
            "nearby_speed_mps": statistics.median(speeds) if speeds else None,
            "nearby_source_delay_s": statistics.median(delays) if delays else None,
        }


def measured_motion(sample, previous):
    if previous is None or any(sample.schedule[field] != previous.schedule[field] for field in ("tripId", "serviceDate")):
        return None
    elapsed = sample.observed - previous.observed
    if not timedelta() < elapsed <= NEIGHBOR_MAX_AGE:
        return None
    return distance_m(sample.position, previous.position) / elapsed.total_seconds()


def position_features(row, target, zone):
    if target.available > target.decision:
        raise ValueError("Target position was not available at its decision time")
    pos, route = target.position, target.schedule
    local = target.decision.astimezone(zone)
    stop = route["nextStop"]
    scheduled = stop["arrivalSeconds"]
    if scheduled is not None:
        day = date.fromisoformat(route["serviceDate"])
        scheduled = (service_time(day, scheduled, zone) - target.decision).total_seconds()
    return {
        "latitude_deg": pos["lat"],
        "longitude_deg": pos["lon"],
        "position_age_s": (target.decision - target.observed).total_seconds(),
        "speed_mps": pos.get("speedMps"),
        "heading_deg": pos.get("bearing"),
        "occupancy_code": pos.get("occupancy"),
        "current_delay_s": row["enriched"]["delaySec"],
        "along_route_m": route["alongRouteMetres"],
        "next_stop_sequence": stop["stopSequence"],
        "scheduled_arrival_in_s": scheduled,
        "local_second_of_day": local.hour * 3600 + local.minute * 60 + local.second,
        "local_weekday": local.weekday(),
    }


def feature_rows(progress, arrivals, weather, calendar, zone, label_counts):
    progress.sort(key=lambda row: timestamp(row["decisionAt"]))
    neighbors = Neighbors(Sample.from_row(row) for row in progress)
    for row in labeled_progress(progress, arrivals, label_counts):
        target = Sample.from_row(row)
        schedule = target.schedule
        stop = schedule["nextStop"]
        yield {
            "feedId": target.vehicle[0],
            "vehicleId": target.vehicle[1],
            "tripId": schedule["tripId"],
            "serviceDate": schedule["serviceDate"],
            "stopId": stop["stopId"],
            "stopSequence": stop["stopSequence"],
            "decisionAt": row["decisionAt"],
            "features": {
                **position_features(row, target, zone),
                **neighbors.at(target),
                **context_features(weather, calendar, target.decision),
            },
            "label": row["label"],
        }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive_home", type=Path)
    parser.add_argument("feed", choices=CITIES)
    parser.add_argument("replay", type=Path)
    parser.add_argument("output", type=Path, help="new directory for features and summary")
    parser.add_argument("--calendar", type=Path, help="archived snapshots of holidays and city event counts")
    args = parser.parse_args()
    schema = json.loads(Path(__file__).with_name("eta_feature_schema.json").read_text(encoding="utf-8"))
    replay = json.loads((args.replay / "replay-summary.json").read_text(encoding="utf-8"))
    start, end = (timestamp(replay[field]) for field in ("decisionFrom", "decisionTo"))
    zone = ZoneInfo(CITIES[args.feed][0])
    weather = load_weather(args.archive_home, args.feed, start, end)
    calendar = load_calendar(args.calendar, args.feed)
    progress = list(rows(args.replay / "progress.jsonl"))
    if not progress or any(row["enriched"]["position"]["feedId"] != args.feed for row in progress):
        raise ValueError("The replay is empty or belongs to a different feed")
    arrivals, _ = processor_arrivals(args.replay / "arrivals.jsonl")
    args.output.mkdir()

    label_counts = Counter()
    present = dict.fromkeys(schema["features"], 0)
    with (args.output / "features.jsonl").open("x", encoding="utf-8", newline="\n") as dataset:
        for row in feature_rows(progress, arrivals, weather, calendar, zone, label_counts):
            fields = row["features"]
            if fields.keys() != present.keys():
                raise ValueError("Feature definitions differ from the declared schema")
            for name in present:
                present[name] += fields[name] is not None
            row["features"] = {name: fields[name] for name in present}
            dataset.write(json.dumps(row, separators=(",", ":"), allow_nan=False) + "\n")
    if not label_counts["labeled"]:
        raise ValueError("The replay has no labeled feature rows")
    summary = {"schema": schema["version"], "feedId": args.feed, "replay": replay, "labels": label_counts, "present": present}
    (args.output / "feature-summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
