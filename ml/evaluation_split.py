"""Chronological assignment of HSL trip instances to the frozen archive split."""

import hashlib
from dataclasses import dataclass
from datetime import datetime, time, timedelta, timezone


UTC = timezone.utc
HOUR = timedelta(hours=1)


def service_time(service_date, seconds, zone):
    """Convert GTFS elapsed time from local noon minus twelve hours to UTC."""
    noon = datetime.combine(service_date, time(12), zone).astimezone(UTC)
    return noon + timedelta(seconds=seconds) - timedelta(hours=12)


def hour(when):
    return when.astimezone(UTC).replace(minute=0, second=0, microsecond=0)


def eligible_hours_digest(start, hour_count, excluded):
    hours = (start + index * HOUR for index in range(hour_count))
    timestamps = (timestamp.astimezone(UTC).isoformat() for timestamp in hours if timestamp not in excluded)
    return hashlib.sha256("\n".join(timestamps).encode("ascii")).hexdigest()


@dataclass(frozen=True)
class Split:
    start: datetime
    end: datetime
    excluded_hours: frozenset

    def contains(self, timestamp):
        return self.start <= timestamp < self.end and hour(timestamp) not in self.excluded_hours

    def covers(self, first, last):
        """Check endpoints and every UTC archive hour they touch."""
        if not self.contains(first) or not self.contains(last):
            return False
        current = hour(first)
        while current < last:
            if current in self.excluded_hours:
                return False
            current += HOUR
        return True


def load_splits(frozen, inventory):
    if frozen["coverage_report_sha256"] != inventory["coverage_report_sha256"]:
        raise ValueError("The archive inventory does not use the frozen coverage report")

    splits = {}
    for name in ("train_candidate", "holdout_candidate"):
        expected, actual = frozen[name], inventory[name]
        start, end = (datetime.fromisoformat(expected[edge]) for edge in ("from", "to_exclusive"))
        if any(expected[edge] != actual[edge] for edge in ("from", "to_exclusive")):
            raise ValueError(f"{name} differs from the frozen dates")
        excluded = set()
        for interval in actual["hsl_excluded_intervals"]:
            first = datetime.fromisoformat(interval["from"])
            last = datetime.fromisoformat(interval["to_exclusive"])
            if not start <= first < last <= end or first != hour(first) or last != hour(last):
                raise ValueError(f"Invalid excluded interval in {name}")
            while first < last:
                excluded.add(first)
                first += HOUR
        total_hours = (end - start) // HOUR
        if total_hours - len(excluded) != actual["checks"]["also_hsl_gtfs_date_covered"]:
            raise ValueError(f"{name} coverage differs from the inventory")
        if eligible_hours_digest(start, total_hours, excluded) != expected["eligible_hours_sha256"]:
            raise ValueError(f"{name} eligible hours differ from the frozen split")
        splits[name] = Split(start, end, frozenset(excluded))

    train, holdout = (splits[name] for name in ("train_candidate", "holdout_candidate"))
    if train.end != holdout.start or train.end - train.start != timedelta(weeks=3) or (
        holdout.end - holdout.start != timedelta(weeks=1)
    ):
        raise ValueError("Expected three evaluation-development weeks followed by one holdout week")
    return splits


def trip_start(descriptor, service_date, zone):
    _, _, day, departure = descriptor.split("/")
    if day != service_date.strftime("%Y%m%d"):
        raise ValueError("HSL position and matched trip disagree on the service date")
    hours, minutes, seconds = map(int, departure.split(":"))
    if hours < 0 or not 0 <= minutes < 60 or not 0 <= seconds < 60:
        raise ValueError("Invalid HSL scheduled departure")
    return service_time(service_date, hours * 3600 + minutes * 60 + seconds, zone)


def select_split(splits, starts_at, observed_at, decision_at, arrival_at, label_available_at):
    if not observed_at <= decision_at < arrival_at <= label_available_at:
        raise ValueError("The evaluation row contains non-causal timestamps")
    for name, split in splits.items():
        if split.start <= starts_at < split.end and split.covers(observed_at, label_available_at):
            return name
    return None
