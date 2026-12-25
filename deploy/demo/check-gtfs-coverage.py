#!/usr/bin/env python3
"""Fail if a demo GTFS snapshot has no service on today's local date.

Reads only calendar files. The newest complete zip in each feed folder is checked.
"""
from __future__ import annotations

import argparse
import csv
import io
import sys
import zipfile
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

FEEDS = {
    "hsl": "Europe/Helsinki",
    "entur-sky": "Europe/Oslo",
    "mbta": "America/New_York",
}
STAMP = "%Y-%m-%dT%H%MZ"
WEEKDAYS = ("monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday")


def last_sunday(year: int, month: int) -> date:
    day = date(year, month + 1, 1) - timedelta(days=1) if month < 12 else date(year, 12, 31)
    return day - timedelta(days=(day.weekday() + 1) % 7)


def nth_sunday(year: int, month: int, n: int) -> date:
    day = date(year, month, 1)
    day += timedelta(days=(6 - day.weekday()) % 7)
    return day + timedelta(weeks=n - 1)


def local_today(zone_name: str) -> date:
    now = datetime.now(timezone.utc)
    year = now.year
    if zone_name in {"Europe/Helsinki", "Europe/Oslo"}:
        start = datetime(year, 3, last_sunday(year, 3).day, 1, tzinfo=timezone.utc)
        end = datetime(year, 10, last_sunday(year, 10).day, 1, tzinfo=timezone.utc)
        offset = 3 if start <= now < end else 2
        if zone_name == "Europe/Oslo":
            offset -= 1
    elif zone_name == "America/New_York":
        start = datetime(year, 3, nth_sunday(year, 3, 2).day, 7, tzinfo=timezone.utc)
        end = datetime(year, 11, nth_sunday(year, 11, 1).day, 6, tzinfo=timezone.utc)
        offset = -4 if start <= now < end else -5
    else:
        raise ValueError(zone_name)
    return (now + timedelta(hours=offset)).date()


def latest_zip(feed_dir: Path) -> Path | None:
    newest: tuple[datetime, Path] | None = None
    if not feed_dir.is_dir():
        return None
    for path in feed_dir.glob("*.zip"):
        sha = path.with_name(path.name + ".sha256")
        if not sha.is_file() or sha.stat().st_size == 0:
            continue
        try:
            taken = datetime.strptime(path.stem, STAMP)
        except ValueError:
            continue
        if newest is None or taken > newest[0]:
            newest = (taken, path)
    return None if newest is None else newest[1]


def read_table(archive: zipfile.ZipFile, name: str) -> list[dict[str, str]]:
    try:
        raw = archive.read(name)
    except KeyError:
        return []
    text = raw.decode("utf-8-sig")
    return list(csv.DictReader(io.StringIO(text)))


def parse_day(value: str) -> date | None:
    value = (value or "").strip()
    if len(value) != 8 or not value.isdigit():
        return None
    return date(int(value[0:4]), int(value[4:6]), int(value[6:8]))


def active_services(archive: zipfile.ZipFile, day: date) -> set[str]:
    weekday = WEEKDAYS[day.weekday()]
    active: set[str] = set()
    for row in read_table(archive, "calendar.txt"):
        start = parse_day(row.get("start_date", ""))
        end = parse_day(row.get("end_date", ""))
        if start is None or end is None or day < start or day > end:
            continue
        if (row.get(weekday) or "").strip() == "1":
            service = (row.get("service_id") or "").strip()
            if service:
                active.add(service)
    for row in read_table(archive, "calendar_dates.txt"):
        if parse_day(row.get("date", "")) != day:
            continue
        service = (row.get("service_id") or "").strip()
        if not service:
            continue
        kind = (row.get("exception_type") or "").strip()
        if kind == "1":
            active.add(service)
        elif kind == "2":
            active.discard(service)
    return active


def feed_end(archive: zipfile.ZipFile) -> date | None:
    rows = read_table(archive, "feed_info.txt")
    if not rows:
        return None
    return parse_day(rows[0].get("feed_end_date", ""))


def check_feed(root: Path, feed: str, zone_name: str) -> str | None:
    zip_path = latest_zip(root / feed)
    if zip_path is None:
        return f"{feed}: no complete GTFS zip under {root / feed}"
    today = local_today(zone_name)
    try:
        with zipfile.ZipFile(zip_path) as archive:
            end = feed_end(archive)
            services = active_services(archive, today)
    except zipfile.BadZipFile:
        return f"{feed}: {zip_path.name} is not a valid zip"
    if end is not None and today > end:
        return f"{feed}: {zip_path.name} ended on {end.isoformat()}, today is {today.isoformat()} ({zone_name})"
    if not services:
        return f"{feed}: {zip_path.name} has no service on {today.isoformat()} ({zone_name})"
    print(f"{feed}: {zip_path.name} covers {today.isoformat()} ({zone_name}), {len(services)} services")
    return None


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="GTFS root with hsl, entur-sky and mbta folders")
    args = parser.parse_args()
    errors = [error for feed, zone in FEEDS.items() if (error := check_feed(args.root, feed, zone))]
    for error in errors:
        print(error, file=sys.stderr)
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
