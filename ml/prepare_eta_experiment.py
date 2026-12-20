"""Pin archive windows for the first versioned ETA training experiment."""

import argparse
import hashlib
import json
from datetime import datetime, timedelta, timezone
from pathlib import Path

from archive_manifest import coverage_grid, schedule_for, schedule_index, verify_pilot
from eta_context import timestamp
from evaluate_hsl_baselines import load_json
from evaluation_split import load_splits


FEEDS = {
    "hsl": (("hsl", "hsl-tu", "hsl-stop"), None),
    "mbta": (("mbta-vp",), "mbta-tu"),
    "entur-sky": (("entur-sky-vm",), "entur-sky-et"),
}
WINDOWS = (
    ("helsinki-week1", "hsl", "2026-11-09T08:15", "2026-11-09T08:25"),
    ("helsinki-week2", "hsl", "2026-11-17T08:15", "2026-11-17T08:25"),
    ("helsinki-week3", "hsl", "2026-11-26T08:00", "2026-11-26T09:00"),
    ("boston-week3", "mbta", "2026-11-26T13:00", "2026-11-26T13:15"),
    ("helsinki-holdout", "hsl", "2026-12-02T08:15", "2026-12-02T08:35"),
    ("boston-holdout", "mbta", "2026-12-02T13:15", "2026-12-02T13:55"),
    ("bergen-holdout", "entur-sky", "2026-12-02T08:15", "2026-12-02T08:55"),
)
# City training keeps the Helsinki v1 windows and the December 2 holdouts.
# Boston's 15-minute week-3 slice is replaced by a full local-morning hour so
# the same receive minutes are not counted twice. Bergen enters fit and tune.
CITY_WINDOWS = (
    ("helsinki-week1", "hsl", "2026-11-09T08:15", "2026-11-09T08:25"),
    ("helsinki-week2", "hsl", "2026-11-17T08:15", "2026-11-17T08:25"),
    ("helsinki-week3", "hsl", "2026-11-26T08:00", "2026-11-26T09:00"),
    ("boston-fit-1117", "mbta", "2026-11-17T13:00", "2026-11-17T14:00"),
    ("boston-fit-1118", "mbta", "2026-11-18T13:00", "2026-11-18T14:00"),
    ("boston-fit-1120", "mbta", "2026-11-20T13:00", "2026-11-20T14:00"),
    ("bergen-fit-1109", "entur-sky", "2026-11-09T08:00", "2026-11-09T09:00"),
    ("bergen-fit-1117", "entur-sky", "2026-11-17T08:00", "2026-11-17T09:00"),
    ("bergen-fit-1118", "entur-sky", "2026-11-18T08:00", "2026-11-18T09:00"),
    ("bergen-fit-1119", "entur-sky", "2026-11-19T08:00", "2026-11-19T09:00"),
    ("bergen-fit-1120", "entur-sky", "2026-11-20T08:00", "2026-11-20T09:00"),
    ("boston-tune-1123", "mbta", "2026-11-23T13:00", "2026-11-23T14:00"),
    ("boston-tune-1124", "mbta", "2026-11-24T13:00", "2026-11-24T14:00"),
    ("bergen-tune-1124", "entur-sky", "2026-11-24T08:00", "2026-11-24T09:00"),
    ("bergen-tune-1126", "entur-sky", "2026-11-26T08:00", "2026-11-26T09:00"),
    ("helsinki-holdout", "hsl", "2026-12-02T08:15", "2026-12-02T08:35"),
    ("boston-holdout", "mbta", "2026-12-02T13:15", "2026-12-02T13:55"),
    ("boston-holdout-1201", "mbta", "2026-12-01T13:00", "2026-12-01T14:00"),
    ("boston-holdout-1204", "mbta", "2026-12-04T13:00", "2026-12-04T14:00"),
    ("bergen-holdout", "entur-sky", "2026-12-02T08:15", "2026-12-02T08:55"),
    ("bergen-holdout-1201", "entur-sky", "2026-12-01T08:00", "2026-12-01T09:00"),
)
TRAIN_CITIES = ("hsl", "mbta", "entur-sky")


def choose_gtfs(root, feed, first, last, hsl_snapshots):
    if feed == "hsl":
        snapshot = schedule_for(hsl_snapshots, first, last)
    else:
        candidates = [
            path for path in (root / "gtfs" / feed).glob("*.zip")
            if datetime.strptime(path.stem, "%Y-%m-%dT%H%MZ").replace(tzinfo=timezone.utc) <= first
        ]
        snapshot = max(candidates, default=None)
    if snapshot is None:
        raise ValueError(f"No {feed} schedule available at {first}")
    return snapshot


def prepare(root, coverage_path, inventory, output, city_training=False):
    frozen_path = Path(__file__).with_name("hsl_evaluation_split.json")
    splits = load_splits(load_json(frozen_path), inventory)
    report_bytes = coverage_path.read_bytes()
    if hashlib.sha256(report_bytes).hexdigest() != inventory["coverage_report_sha256"]:
        raise ValueError("The coverage report differs from the frozen inventory")
    grid = coverage_grid(report_bytes.decode("utf-8-sig").replace("\r\n", "\n"))
    hsl_snapshots, _ = schedule_index(root)
    windows = {}
    selected = CITY_WINDOWS if city_training else WINDOWS
    for name, feed, from_text, to_text in selected:
        start, end = (timestamp(value + "+00:00") for value in (from_text, to_text))
        warmup = timedelta(minutes=30 if name == "helsinki-week3" else 15)
        first, last = start - warmup, end + timedelta(minutes=30)
        covered = any(split.covers(first, last - timedelta(microseconds=1)) for split in splits.values())
        if not covered:
            raise ValueError(f"{name} crosses a frozen gap or split boundary")
        replay_feeds, separate_forecast = FEEDS[feed]
        all_feeds = (*replay_feeds, separate_forecast) if separate_forecast else replay_feeds
        snapshot = choose_gtfs(root, feed, first, last, hsl_snapshots)
        pilot = verify_pilot(root, grid, snapshot, all_feeds, (first, start, end, last))
        for raw in replay_feeds:
            if pilot["feeds"][raw]["missing_receive_minutes"]:
                raise ValueError(f"Uncovered replay minutes for {name} and {raw}")
        windows[name] = {"feed": feed, "separate_forecast": separate_forecast, "pilot": pilot}
    output.mkdir()
    for name, window in windows.items():
        replay = {f"{window['feed']}_pilot": window["pilot"]}
        (output / f"{name}.json").write_text(json.dumps(replay, indent=2) + "\n", encoding="utf-8")
    plan = {"coverage_report_sha256": inventory["coverage_report_sha256"], "windows": windows}
    if city_training:
        plan["version"] = "eta-lgbm-v2"
        plan["train_cities"] = list(TRAIN_CITIES)
    (output / "plan.json").write_text(json.dumps(plan, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive_home", type=Path)
    parser.add_argument("coverage", type=Path)
    parser.add_argument("inventory", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--cities", action="store_true", help="train Helsinki, Boston and Bergen together")
    args = parser.parse_args()
    prepare(args.archive_home, args.coverage, load_json(args.inventory), args.output, args.cities)
