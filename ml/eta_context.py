"""Archived city context visible at an ETA decision."""

import json
from collections import defaultdict
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone

from build_hsl_pilot import rows


UTC = timezone.utc
WEATHER_AGE = timedelta(hours=1)
CITIES = {
    "hsl": ("Europe/Helsinki", 60.1699, 24.9384),
    "entur-sky": ("Europe/Oslo", 60.3913, 5.3221),
    "mbta": ("America/New_York", 42.3601, -71.0589),
}
WEATHER = {
    "temperature_c": ("temperature_2m", "\u00b0C"),
    "precipitation_mm": ("precipitation", "mm"),
    "wind_speed_mps": ("wind_speed_10m", "m/s"),
}
CALENDAR = {"public_holiday": bool, "active_city_events": int}


def timestamp(value):
    result = datetime.fromisoformat(value)
    if result.utcoffset() is None:
        raise ValueError(f"Expected an explicit UTC offset: {value}")
    return result.astimezone(UTC)


@dataclass(frozen=True)
class ContextValue:
    available: datetime
    start: datetime
    end: datetime
    value: object


def as_of(values, decision):
    return max(
        (row for row in values if row.available <= decision and row.start <= decision < row.end),
        key=lambda row: (row.start, row.available),
        default=None,
    )


def load_calendar(path, feed):
    context = defaultdict(list)
    if path is None:
        return context
    seen = {}
    for row in rows(path):
        if row["feedId"] != feed:
            continue
        kind = row["kind"]
        value = row["value"]
        expected = CALENDAR.get(kind)
        if type(value) is not expected or (expected is int and value < 0):
            raise ValueError(f"Invalid value for context signal {kind}")
        available, start, end = (timestamp(row[key]) for key in ("availableAt", "validFrom", "validTo"))
        if start >= end:
            raise ValueError(f"Invalid context validity interval for {kind}")
        if seen.setdefault((kind, available, start), (end, value)) != (end, value):
            raise ValueError(f"Conflicting archived context for {kind}")
        context[kind].append(ContextValue(available, start, end, value))
    return context


def decode_weather(payload, feed, available):
    _, latitude, longitude = CITIES[feed]
    matches = [
        point for point in json.loads(payload)
        if abs(point["latitude"] - latitude) <= 0.1 and abs(point["longitude"] - longitude) <= 0.1
    ]
    if not matches:
        return None
    if len(matches) != 1 or matches[0]["utc_offset_seconds"] != 0:
        raise ValueError(f"Unexpected archived weather location or offset for {feed}")
    point, = matches
    current = point["current"]
    observed = datetime.fromisoformat(current["time"])
    observed = observed.replace(tzinfo=UTC) if observed.tzinfo is None else observed.astimezone(UTC)
    values = {}
    for feature, (field, unit) in WEATHER.items():
        value = current.get(field)
        if value is not None and (point["current_units"].get(field) != unit or type(value) not in (int, float)):
            raise ValueError(f"Unexpected archived weather unit or value for {field}")
        values[feature] = value
    return ContextValue(available, observed, observed + WEATHER_AGE, values)


def load_weather(archive_home, feed, start, end):
    import pyarrow.parquet as pq

    earliest = start - WEATHER_AGE
    hour = earliest.replace(minute=0, second=0, microsecond=0)
    weather = []
    while hour < end:
        directory = archive_home / "archive" / "weather" / hour.strftime("%Y-%m-%d")
        for path in sorted(directory.glob(f"weather-{hour:%Y%m%dT%HZ}-*.parquet")):
            for record in pq.read_table(path, columns=["received_at_unix_ms", "payload"]).to_pylist():
                received = datetime.fromtimestamp(record["received_at_unix_ms"] / 1000, UTC)
                if earliest <= received < end:
                    value = decode_weather(record["payload"], feed, received)
                    if value is not None:
                        weather.append(value)
        hour += timedelta(hours=1)
    return weather


def context_features(weather, calendar, decision):
    conditions = as_of(weather, decision)
    values = conditions.value.copy() if conditions else dict.fromkeys(WEATHER)
    for kind in CALENDAR:
        snapshot = as_of(calendar.get(kind, ()), decision)
        values[kind] = snapshot.value if snapshot else None
    return values
