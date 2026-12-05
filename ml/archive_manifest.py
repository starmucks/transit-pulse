"""Inventory the collector coverage report and verify the HSL ETA pilot inputs."""

import argparse
import csv
import hashlib
import io
import json
import re
import zipfile
from collections import Counter
from datetime import datetime, timedelta, timezone
from itertools import groupby
from pathlib import Path
from zoneinfo import ZoneInfo

HOUR = timedelta(hours=1)
HELSINKI = ZoneInfo("Europe/Helsinki")
FEEDS = ("hsl", "hsl-tu", "hsl-stop", "entur-sky-vm", "entur-sky-et", "mbta-vp", "mbta-tu", "weather")
GRID = re.compile(r"^(\S+) +((?:20)\d\d-\d\d-\d\d) ([█▒· ]{24})$", re.MULTILINE)
STATES = {"█": "ok", "▒": "partial", "·": "missing", " ": "outside_report"}

# Whole UTC hours intersecting the excluded windows in the report's manual notes.
EXCLUSIONS = (
    ("2026-11-06T18", "2026-11-08T04"),
    ("2026-11-09T13", "2026-11-09T17"),
    ("2026-11-10T06", "2026-11-13T10"),
    ("2026-11-13T11", "2026-11-13T20"),
    ("2026-11-22T12", "2026-11-22T22"),
    ("2026-11-25T06", "2026-11-25T19"),
    ("2026-11-26T16", "2026-11-26T18"),
    ("2026-11-27T15", "2026-11-27T16"),
)


def utc(value):
    return datetime.fromisoformat(value).replace(tzinfo=timezone.utc)


def hours(start, end):
    while start < end:
        yield start
        start += HOUR


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def coverage_grid(report):
    grid = {
        (feed, utc(f"{day}T{index:02}")): STATES[symbol]
        for feed, day, slots in GRID.findall(report)
        for index, symbol in enumerate(slots)
    }
    # The collector publishes weather presence as a summary and problem windows.
    weather = re.search(r"^\| weather \| (\S+) (\d{2})Z \| (\d+) \|", report, re.MULTILINE)
    if weather is None or "### weather\n" not in report:
        raise ValueError("No weather presence data in COVERAGE.md")
    first = utc(f"{weather[1]}T{weather[2]}")
    for hour in hours(first, first + int(weather[3]) * HOUR):
        grid["weather", hour] = "ok"
    windows = report.partition("### weather\n")[2].partition("\n#")[0]
    timestamp = r"(\d{4}-\d{2}-\d{2}) (\d{2})Z"
    for day, hour, last_day, last_hour in re.findall(rf"\| {timestamp} \| {timestamp} \|", windows):
        for missing in hours(utc(f"{day}T{hour}"), utc(f"{last_day}T{last_hour}") + HOUR):
            grid["weather", missing] = "missing"
    return grid


def schedule_index(root):
    snapshots = []
    undated = []
    for path in sorted((root / "gtfs" / "hsl").glob("*.zip")):
        with zipfile.ZipFile(path) as archive, archive.open("feed_info.txt") as stream:
            info = next(csv.DictReader(io.TextIOWrapper(stream, encoding="utf-8-sig")), {})
        if not info.get("feed_start_date") or not info.get("feed_end_date"):
            undated.append(path.relative_to(root).as_posix())
            continue
        captured_at = datetime.strptime(path.stem, "%Y-%m-%dT%H%MZ").replace(tzinfo=timezone.utc)
        snapshots.append((captured_at, info["feed_start_date"], info["feed_end_date"], path))
    return snapshots, undated


def schedule_for(snapshots, hour, through):
    first = hour.astimezone(HELSINKI).strftime("%Y%m%d")
    last = through.astimezone(HELSINKI).strftime("%Y%m%d")
    for captured_at, start, end, path in reversed(snapshots):
        if captured_at <= hour and start <= first and last <= end:
            return path
    return None


def summarize(grid, snapshots, start, end):
    excluded = [(utc(first), utc(last)) for first, last in EXCLUSIONS]
    feed_states = {feed: [] for feed in FEEDS}
    hsl_states = []
    checks = Counter()
    for hour in hours(start, end):
        manually_excluded = any(first <= hour < last for first, last in excluded)
        states = {feed: grid.get((feed, hour), "outside_report") for feed in FEEDS}
        for feed, state in states.items():
            feed_states[feed].append((hour, state))
        if manually_excluded:
            checks["excluded_by_manual_notes"] += 1
            eligibility = "excluded_by_manual_notes"
        elif states["hsl"] != "ok" or states["hsl-tu"] != "ok":
            eligibility = "position_or_prediction_incomplete"
        else:
            checks["hsl_position_and_prediction_ok"] += 1
            if states["hsl-stop"] != "ok":
                eligibility = "stop_feed_incomplete"
            else:
                checks["also_hsl_stop_ok"] += 1
                eligibility = "gtfs_unavailable"
                if schedule_for(snapshots, hour, hour + HOUR + timedelta(minutes=30)):
                    checks["also_hsl_gtfs_date_covered"] += 1
                    eligibility = "candidate"
        hsl_states.append((hour, eligibility))
    return {
        "from": start.isoformat(),
        "to_exclusive": end.isoformat(),
        "feeds": {
            feed: {
                "grades": Counter(state for _, state in states),
                "incomplete_intervals": intervals(states, "ok"),
            }
            for feed, states in feed_states.items()
        },
        "checks": checks,
        "hsl_excluded_intervals": intervals(hsl_states, "candidate"),
    }


def intervals(states, accepted):
    result = []
    for state, group in groupby(states, key=lambda entry: entry[1]):
        if state != accepted:
            first, *rest = (hour for hour, _ in group)
            last = rest[-1] if rest else first
            result.append({"from": first.isoformat(), "to_exclusive": (last + HOUR).isoformat(), "reason": state})
    return result


def verify_pilot(root, grid, schedule, feeds, window):
    import pyarrow as pa
    import pyarrow.compute as pc
    import pyarrow.parquet as pq

    start, decision_start, decision_end, end = window
    schedule_hash = digest(schedule)
    if schedule_hash != schedule.with_suffix(".zip.sha256").read_text().split()[0]:
        raise ValueError(f"GTFS checksum mismatch: {schedule.name}")

    first_minute, last_minute = (int(value.timestamp()) // 60 for value in (start, end))
    minute_width = pa.scalar(60000, type=pa.int64())
    inputs = {}
    for feed in feeds:
        minutes = set()
        files = []
        for hour in hours(start.replace(minute=0), end):
            if grid.get((feed, hour)) != "ok":
                raise ValueError(f"COVERAGE marks {feed} at {hour.isoformat()} as incomplete")
            directory = root / "archive" / feed / hour.strftime("%Y-%m-%d")
            parts = sorted(directory.glob(f"{feed}-{hour:%Y%m%dT%HZ}-*.parquet"))
            if not parts:
                raise ValueError(f"No closed Parquet files for {feed} at {hour.isoformat()}")
            for path in parts:
                parquet = pq.ParquetFile(path)
                files.append({"path": path.relative_to(root).as_posix(), "file_rows": parquet.metadata.num_rows})
                for batch in parquet.iter_batches(columns=["received_at_unix_ms"]):
                    minutes.update(pc.unique(pc.divide(batch.column(0), minute_width)).to_pylist())
        missing = sorted(set(range(first_minute, last_minute)) - minutes)
        inputs[feed] = {
            "files": files,
            "missing_receive_minutes": [datetime.fromtimestamp(value * 60, timezone.utc).isoformat() for value in missing],
        }
    return {
        "read_from": start.isoformat(),
        "decision_from": decision_start.isoformat(),
        "decision_to_exclusive": decision_end.isoformat(),
        "read_to_exclusive": end.isoformat(),
        "gtfs": {"path": schedule.relative_to(root).as_posix(), "sha256": schedule_hash},
        "feeds": inputs,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive_home", type=Path, help="directory with COVERAGE.md, archive/ and gtfs/")
    parser.add_argument("--coverage-report", type=Path, help="saved copy of the report snapshot")
    parser.add_argument("--shared-feature-pilots", action="store_true", help="include the Bergen and Boston position pilots")
    args = parser.parse_args()
    root = args.archive_home
    report = args.coverage_report or root / "COVERAGE.md"
    report_bytes = report.read_bytes()
    grid = coverage_grid(report_bytes.decode("utf-8-sig").replace("\r\n", "\n"))
    missing_feeds = set(FEEDS) - {feed for feed, _ in grid}
    if missing_feeds:
        raise ValueError(f"No hourly rows in COVERAGE.md for: {', '.join(sorted(missing_feeds))}")
    snapshots, undated = schedule_index(root)
    window = tuple(map(utc, ("2026-11-26T07:30", "2026-11-26T08:00", "2026-11-26T09:00", "2026-11-26T09:30")))
    schedule = schedule_for(snapshots, window[0], window[-1])
    if schedule is None:
        raise ValueError("No matching GTFS snapshot for the HSL pilot")
    manifest = {
        "coverage_report_sha256": hashlib.sha256(report_bytes).hexdigest(),
        "hsl_gtfs_dated_snapshots": len(snapshots),
        "hsl_gtfs_undated_snapshots": undated,
        "manual_exclusions_utc": EXCLUSIONS,
        "train_candidate": summarize(grid, snapshots, utc("2026-11-07"), utc("2026-11-28")),
        "holdout_candidate": summarize(grid, snapshots, utc("2026-11-28"), utc("2026-12-05")),
        "hsl_pilot": verify_pilot(root, grid, schedule, ("hsl", "hsl-tu", "hsl-stop"), window),
    }
    if args.shared_feature_pilots:
        for feed, position_feed, times in (
            ("entur-sky", "entur-sky-vm", ("07:45", "08:00", "08:15", "08:45")),
            ("mbta", "mbta-vp", ("12:45", "13:00", "13:15", "13:45")),
        ):
            window = tuple(utc(f"2026-11-26T{time}") for time in times)
            schedule = root / "gtfs" / feed / "2026-11-26T0235Z.zip"
            manifest[f"{feed}_pilot"] = verify_pilot(root, grid, schedule, (position_feed,), window)
    print(json.dumps(manifest, indent=2))


if __name__ == "__main__":
    main()
