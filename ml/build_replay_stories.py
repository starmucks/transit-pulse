"""Build the checked-in map replay stories from archive positions and holdout rows."""

from __future__ import annotations

import argparse
import csv
import io
import json
import math
import zipfile
from datetime import datetime, timedelta, timezone
from pathlib import Path
from zoneinfo import ZoneInfo

import lightgbm as lgb
import numpy as np
import pyarrow.parquet as pq
from google.transit import gtfs_realtime_pb2

ROOT = Path(__file__).resolve().parents[1]
MODEL_PATH = ROOT / "artifacts/eta-city-experiment/model-v2-entur60/model.txt"
STORY_DIR = ROOT / "web/src/map/stories"
CACHE_DIR = ROOT / "artifacts/eta-city-experiment/replays/story-positions"

HELSINKI_ARCHIVE = Path(r"D:\TransitPulse\archive\hsl\2026-12-02\hsl-20261202T08Z-0.parquet")
BOSTON_ARCHIVE = Path(r"D:\TransitPulse\archive\mbta-vp\2026-12-02\mbta-vp-20261202T13Z-0.parquet")
HELSINKI_GTFS = Path(r"D:\TransitPulse\gtfs\hsl\2026-12-01T1431Z.zip")
BOSTON_GTFS = Path(r"D:\TransitPulse\gtfs\mbta\2026-12-02T0232Z.zip")

OCCUPANCY_RU = {
    0: "салон пустой",
    1: "много свободных мест",
    2: "мало свободных мест",
    3: "остались только стоячие места",
    4: "в салоне тесно",
    5: "салон полный",
    6: "машина не берёт пассажиров",
}
OCCUPANCY_EN = {
    0: "the vehicle is empty",
    1: "many seats are free",
    2: "a few seats are free",
    3: "only standing room is left",
    4: "standing room is crowded",
    5: "the vehicle is full",
    6: "the vehicle is not taking passengers",
}
NOUN = {
    "bus": {"ru": "автобус", "en": "bus", "ruCap": "Автобус", "enCap": "The bus"},
    "tram": {"ru": "трамвай", "en": "tram", "ruCap": "Трамвай", "enCap": "The tram"},
}


def utc(year: int, month: int, day: int, hour: int, minute: int, second: int = 0) -> datetime:
    return datetime(year, month, day, hour, minute, second, tzinfo=timezone.utc)


STORIES = [
    {
        "storyId": "helsinki-bus-70",
        "feedId": "hsl",
        "mode": "bus",
        "vehicleId": "12/24",
        "tripId": "1070_20261130_Ke_1_0945",
        "routeId": "1070",
        "windowStart": utc(2026, 12, 2, 8, 14, 40),
        "windowEnd": utc(2026, 12, 2, 8, 31, 12),
        "topicMark": "/bus/0012/00024/",
        "labelRu": "Хельсинки · 70",
        "labelEn": "Helsinki · 70",
        "archive": HELSINKI_ARCHIVE,
        "gtfs": HELSINKI_GTFS,
        "progress": ROOT / "artifacts/eta-city-experiment/replays/helsinki-holdout/progress.jsonl",
        "arrivals": ROOT / "artifacts/eta-city-experiment/replays/helsinki-holdout/arrivals.jsonl",
        "holdout": ROOT / "artifacts/eta-city-experiment/datasets-entur60/helsinki-holdout/rows.jsonl",
        "source": "hsl",
    },
    {
        "storyId": "helsinki-tram-7",
        "feedId": "hsl",
        "mode": "tram",
        "vehicleId": "40/102",
        "tripId": "1007_20261130_Ke_1_0944",
        "routeId": "1007",
        "windowStart": utc(2026, 12, 2, 8, 14, 40),
        "windowEnd": utc(2026, 12, 2, 8, 31, 12),
        "topicMark": "/tram/0040/00102/",
        "labelRu": "Хельсинки · трамвай 7",
        "labelEn": "Helsinki · tram 7",
        "archive": HELSINKI_ARCHIVE,
        "gtfs": HELSINKI_GTFS,
        "progress": ROOT / "artifacts/eta-city-experiment/replays/helsinki-holdout/progress.jsonl",
        "arrivals": ROOT / "artifacts/eta-city-experiment/replays/helsinki-holdout/arrivals.jsonl",
        "holdout": ROOT / "artifacts/eta-city-experiment/datasets-entur60/helsinki-holdout/rows.jsonl",
        "source": "hsl",
    },
    {
        "storyId": "helsinki-bus-717",
        "feedId": "hsl",
        "mode": "bus",
        "vehicleId": "12/1339",
        "tripId": "4717_20261201_Ke_2_0925",
        "routeId": "4717",
        "windowStart": utc(2026, 12, 2, 8, 14, 40),
        "windowEnd": utc(2026, 12, 2, 8, 27, 45),
        "topicMark": "/bus/0012/01339/",
        "labelRu": "Хельсинки · 717",
        "labelEn": "Helsinki · 717",
        "archive": HELSINKI_ARCHIVE,
        "gtfs": HELSINKI_GTFS,
        "progress": ROOT / "artifacts/eta-city-experiment/replays/helsinki-holdout/progress.jsonl",
        "arrivals": ROOT / "artifacts/eta-city-experiment/replays/helsinki-holdout/arrivals.jsonl",
        "holdout": ROOT / "artifacts/eta-city-experiment/datasets-entur60/helsinki-holdout/rows.jsonl",
        "source": "hsl",
    },
    {
        "storyId": "boston-bus-9",
        "feedId": "mbta",
        "mode": "bus",
        "vehicleId": "y1914",
        "tripId": "78180948",
        "routeId": "9",
        "windowStart": utc(2026, 12, 2, 13, 14, 50),
        "windowEnd": utc(2026, 12, 2, 13, 45, 20),
        "topicMark": None,
        "labelRu": "Бостон · 9",
        "labelEn": "Boston · 9",
        "archive": BOSTON_ARCHIVE,
        "gtfs": BOSTON_GTFS,
        "progress": ROOT / "artifacts/eta-city-experiment/replays/boston-holdout/progress.jsonl",
        "arrivals": ROOT / "artifacts/eta-city-experiment/replays/boston-holdout/arrivals.jsonl",
        "holdout": ROOT / "artifacts/eta-city-experiment/datasets-entur60/boston-holdout/rows.jsonl",
        "source": "mbta",
    },
    {
        "storyId": "boston-bus-23",
        "feedId": "mbta",
        "mode": "bus",
        "vehicleId": "y1734",
        "tripId": "78182174",
        "routeId": "23",
        "windowStart": utc(2026, 12, 2, 13, 19, 40),
        "windowEnd": utc(2026, 12, 2, 13, 46, 55),
        "topicMark": None,
        "labelRu": "Бостон · 23",
        "labelEn": "Boston · 23",
        "archive": BOSTON_ARCHIVE,
        "gtfs": BOSTON_GTFS,
        "progress": ROOT / "artifacts/eta-city-experiment/replays/boston-holdout/progress.jsonl",
        "arrivals": ROOT / "artifacts/eta-city-experiment/replays/boston-holdout/arrivals.jsonl",
        "holdout": ROOT / "artifacts/eta-city-experiment/datasets-entur60/boston-holdout/rows.jsonl",
        "source": "mbta",
    },
]


def parse_utc(value: str) -> datetime:
    return datetime.fromisoformat(value.replace("Z", "+00:00")).astimezone(timezone.utc)


def ms(value: datetime) -> int:
    return int(value.timestamp() * 1000)


def clock(value: datetime, zone: ZoneInfo) -> str:
    rounded = datetime.fromtimestamp(round(value.timestamp()), timezone.utc)
    return rounded.astimezone(zone).strftime("%H:%M:%S")


def round_seconds(value: float) -> int:
    return int(math.floor(value + 0.5))


def delay_phrase(delay: int | None, locale: str) -> str:
    if delay is None:
        return "задержка неизвестна" if locale == "ru" else "delay unknown"
    if delay == 0:
        return "вовремя" if locale == "ru" else "on time"
    if delay > 0:
        return f"опаздывает на {delay} с" if locale == "ru" else f"{delay} s late"
    ahead = abs(delay)
    return f"идёт на {ahead} с раньше" if locale == "ru" else f"{ahead} s early"


def signed_delay(delay: int | None, locale: str) -> str:
    if delay is None:
        return "неизвестна" if locale == "ru" else "unknown"
    if delay == 0:
        return "0 с" if locale == "ru" else "0 s"
    unit = "с" if locale == "ru" else "s"
    return f"+{delay} {unit}" if delay > 0 else f"−{abs(delay)} {unit}"


def delay_band(delay: int) -> str:
    if delay > 180:
        return "late"
    if delay > 60:
        return "delayed"
    return "onTime"


def sample_delay(sample: dict) -> int | None:
    delay = sample["enriched"].get("delaySec")
    if delay is None:
        delay = sample["enriched"]["position"].get("delaySec")
    return delay


def load_progress(path: Path, vehicle_id: str, trip_id: str, start: datetime, end: datetime) -> list[dict]:
    rows = []
    with path.open(encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            position = row["enriched"]["position"]
            schedule = row["enriched"]["schedule"]
            if position.get("vehicleId") != vehicle_id or schedule.get("tripId") != trip_id:
                continue
            when = parse_utc(row["decisionAt"])
            if start <= when <= end:
                rows.append(row)
    if len(rows) < 2:
        raise ValueError(f"Expected progress samples for {vehicle_id} {trip_id}")
    return rows


def load_arrivals(path: Path, vehicle_id: str, trip_id: str) -> list[dict]:
    arrivals = []
    with path.open(encoding="utf-8") as stream:
        for line in stream:
            arrival = json.loads(line)["arrival"]
            if arrival.get("vehicleId") == vehicle_id and arrival.get("tripId") == trip_id:
                arrivals.append(arrival)
    return arrivals


def load_holdout(path: Path, vehicle_id: str, trip_id: str) -> list[dict]:
    rows = []
    with path.open(encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            if row.get("vehicleId") == vehicle_id and row.get("tripId") == trip_id:
                rows.append(row)
    if not rows:
        raise ValueError(f"Holdout rows for {vehicle_id} {trip_id} are missing")
    return rows


def read_gtfs(zip_path: Path, trip_id: str) -> tuple[list[dict], list[list[float]], str, str]:
    with zipfile.ZipFile(zip_path) as archive:
        routes = {
            row["route_id"]: row
            for row in csv.DictReader(io.TextIOWrapper(archive.open("routes.txt"), encoding="utf-8-sig"))
        }
        trips = list(csv.DictReader(io.TextIOWrapper(archive.open("trips.txt"), encoding="utf-8-sig")))
        trip = next(row for row in trips if row["trip_id"] == trip_id)
        shape_id = trip["shape_id"]
        stops = {
            row["stop_id"]: row
            for row in csv.DictReader(io.TextIOWrapper(archive.open("stops.txt"), encoding="utf-8-sig"))
        }
        stop_times = [
            row
            for row in csv.DictReader(io.TextIOWrapper(archive.open("stop_times.txt"), encoding="utf-8-sig"))
            if row["trip_id"] == trip_id
        ]
        shape_rows = [
            row
            for row in csv.DictReader(io.TextIOWrapper(archive.open("shapes.txt"), encoding="utf-8-sig"))
            if row["shape_id"] == shape_id
        ]
    stop_times.sort(key=lambda row: int(row["stop_sequence"]))
    trip_stops = []
    for row in stop_times:
        stop = stops[row["stop_id"]]
        trip_stops.append(
            {
                "stopId": row["stop_id"],
                "name": stop["stop_name"],
                "lat": float(stop["stop_lat"]),
                "lon": float(stop["stop_lon"]),
                "sequence": int(row["stop_sequence"]),
                "arrivalSeconds": arrival_seconds(row["arrival_time"]),
            }
        )
    shape_rows.sort(key=lambda row: int(row["shape_pt_sequence"]))
    shape = [[float(row["shape_pt_lon"]), float(row["shape_pt_lat"])] for row in shape_rows]
    if len(trip_stops) < 2 or len(shape) < 2:
        raise ValueError(f"Trip stops or shape are incomplete for {trip_id}")
    route = routes[trip["route_id"]]
    short_name = route.get("route_short_name") or trip["route_id"]
    headsign = trip.get("trip_headsign") or short_name
    return trip_stops, shape, short_name, headsign


def arrival_seconds(value: str) -> int:
    hours, minutes, seconds = (int(part) for part in value.split(":"))
    return hours * 3600 + minutes * 60 + seconds


def cache_path(story_id: str) -> Path:
    return CACHE_DIR / f"{story_id}.json"


def read_cache(story_id: str) -> list[dict] | None:
    path = cache_path(story_id)
    if not path.exists():
        return None
    cached = json.loads(path.read_text(encoding="utf-8"))
    return cached if len(cached) >= 20 else None


def write_cache(story_id: str, positions: list[dict]) -> None:
    CACHE_DIR.mkdir(parents=True, exist_ok=True)
    cache_path(story_id).write_text(json.dumps(positions), encoding="utf-8")


def extract_hsl_positions(stories: list[dict]) -> dict[str, list[dict]]:
    needed = []
    found: dict[str, list[dict]] = {}
    for story in stories:
        cached = read_cache(story["storyId"])
        if cached is not None:
            found[story["storyId"]] = cached
        else:
            needed.append(story)
    if not needed:
        return found

    buckets = {story["storyId"]: [] for story in needed}
    seen = {story["storyId"]: set() for story in needed}
    parquet = pq.ParquetFile(needed[0]["archive"])
    for batch in parquet.iter_batches(batch_size=50_000, columns=["topic", "payload"]):
        topics = batch.column(0)
        payloads = batch.column(1)
        for index in range(batch.num_rows):
            topic = topics[index].as_py()
            story = next((item for item in needed if item["topicMark"] in topic), None)
            if story is None:
                continue
            message = json.loads(payloads[index].as_py())
            point = message.get("VP")
            if not point or str(point.get("route")) != story["routeId"]:
                continue
            observed = parse_utc(point["tst"])
            if observed < story["windowStart"] or observed > story["windowEnd"]:
                continue
            key = point["tst"]
            if key in seen[story["storyId"]]:
                continue
            seen[story["storyId"]].add(key)
            delay = point.get("dl")
            buckets[story["storyId"]].append(
                {
                    "atMs": ms(observed),
                    "lat": float(point["lat"]),
                    "lon": float(point["long"]),
                    "delaySec": None if delay is None else -int(delay),
                    "speedMps": None if point.get("spd") is None else float(point["spd"]),
                    "bearing": None if point.get("hdg") is None else float(point["hdg"]),
                }
            )
    for story in needed:
        positions = buckets[story["storyId"]]
        positions.sort(key=lambda row: row["atMs"])
        if len(positions) < 20:
            raise ValueError(f"Too few archived positions for {story['storyId']}: {len(positions)}")
        write_cache(story["storyId"], positions)
        found[story["storyId"]] = positions
    return found


def extract_boston_positions(story: dict) -> list[dict]:
    cached = read_cache(story["storyId"])
    if cached is not None:
        return cached
    positions = []
    seen = set()
    parquet = pq.ParquetFile(story["archive"])
    for batch in parquet.iter_batches(batch_size=20, columns=["payload"]):
        for payload in batch.column(0).to_pylist():
            feed = gtfs_realtime_pb2.FeedMessage()
            feed.ParseFromString(payload)
            for entity in feed.entity:
                if entity.is_deleted or not entity.HasField("vehicle"):
                    continue
                vehicle = entity.vehicle
                if vehicle.vehicle.id != story["vehicleId"]:
                    continue
                if vehicle.trip.trip_id != story["tripId"]:
                    continue
                if vehicle.timestamp == 0:
                    continue
                observed = datetime.fromtimestamp(vehicle.timestamp, timezone.utc)
                if observed < story["windowStart"] or observed > story["windowEnd"]:
                    continue
                if vehicle.timestamp in seen:
                    continue
                seen.add(vehicle.timestamp)
                positions.append(
                    {
                        "atMs": ms(observed),
                        "lat": float(vehicle.position.latitude),
                        "lon": float(vehicle.position.longitude),
                        "delaySec": None,
                        "speedMps": float(vehicle.position.speed) if vehicle.position.HasField("speed") else None,
                        "bearing": float(vehicle.position.bearing) if vehicle.position.HasField("bearing") else None,
                    }
                )
    positions.sort(key=lambda row: row["atMs"])
    if len(positions) < 20:
        raise ValueError(f"Too few archived positions for {story['storyId']}: {len(positions)}")
    write_cache(story["storyId"], positions)
    return positions


def stamp_processor_delay(positions: list[dict], progress: list[dict]) -> list[dict]:
    samples = [(parse_utc(row["decisionAt"]), sample_delay(row)) for row in progress]
    first_known = next((sample for _, sample in samples if sample is not None), None)
    stamped = []
    for position in positions:
        if position["delaySec"] is not None:
            stamped.append(position)
            continue
        when = datetime.fromtimestamp(position["atMs"] / 1000, timezone.utc)
        delay = first_known
        for decided, sample in samples:
            if decided <= when and sample is not None:
                delay = sample
        stamped.append({**position, "delaySec": delay})
    return stamped


def score_holdout(rows: list[dict], model_path: Path) -> list[dict]:
    booster = lgb.Booster(model_file=str(model_path))
    names = booster.feature_name()
    scored = []
    for row in rows:
        if not row.get("label"):
            continue
        vector = [np.nan if row["features"][name] is None else row["features"][name] for name in names]
        model_eta = max(0.0, float(booster.predict([vector])[0]))
        delay = row["features"]["current_delay_s"]
        scheduled = row["features"]["scheduled_arrival_in_s"]
        schedule_eta = None if delay is None or scheduled is None else scheduled + delay
        official_eta = row.get("officialEtaSeconds")
        actual = row["label"]["etaSeconds"]
        scored.append(
            {
                **row,
                "modelEta": model_eta,
                "scheduleEta": schedule_eta,
                "actualEta": actual,
                "modelError": abs(model_eta - actual),
                "scheduleError": None if schedule_eta is None else abs(schedule_eta - actual),
                "officialError": None if official_eta is None else abs(official_eta - actual),
            }
        )
    return scored


def clip_shape(shape: list[list[float]], positions: list[dict]) -> list[list[float]]:
    def nearest(lat: float, lon: float) -> int:
        best = 0
        best_d = math.inf
        for index, (shape_lon, shape_lat) in enumerate(shape):
            distance = (shape_lat - lat) ** 2 + (shape_lon - lon) ** 2
            if distance < best_d:
                best = index
                best_d = distance
        return best

    start = nearest(positions[0]["lat"], positions[0]["lon"])
    end = nearest(positions[-1]["lat"], positions[-1]["lon"])
    lo, hi = sorted((start, end))
    lo = max(0, lo - 2)
    hi = min(len(shape) - 1, hi + 2)
    return shape[lo : hi + 1]


def next_stop_timeline(progress: list[dict], arrivals: list[dict], stops: list[dict]) -> list[dict]:
    by_id = {stop["stopId"]: stop for stop in stops}
    events = []
    for row in progress:
        nxt = row["enriched"]["schedule"]["nextStop"]
        events.append((parse_utc(row["decisionAt"]), "progress", nxt["stopId"]))
    for arrival in arrivals:
        events.append((parse_utc(arrival["at"]), "arrival", arrival["stopId"]))
    events.sort(key=lambda item: item[0])
    timeline = []
    current = None
    progress_stops = [stop_id for _, kind, stop_id in events if kind == "progress"]
    progress_index = 0
    for when, kind, stop_id in events:
        if kind == "progress":
            current = stop_id
            progress_index += 1
        elif current == stop_id:
            upcoming = progress_stops[progress_index] if progress_index < len(progress_stops) else None
            if upcoming is not None and upcoming != current:
                current = upcoming
        if current and current in by_id and (not timeline or timeline[-1]["stopId"] != current):
            stop = by_id[current]
            timeline.append({"atMs": ms(when), "stopId": current, "name": stop["name"]})
    if not timeline:
        raise ValueError("Next-stop timeline is empty")
    return timeline


def window_stops(stops: list[dict], timeline: list[dict]) -> list[dict]:
    sequences = []
    by_id = {stop["stopId"]: stop for stop in stops}
    for item in timeline:
        sequences.append(by_id[item["stopId"]]["sequence"])
    lo = min(sequences) - 1
    hi = max(sequences)
    return [stop for stop in stops if lo <= stop["sequence"] <= hi]


def model_wins(row: dict) -> bool:
    if row["scheduleError"] is None or row["officialError"] is None:
        return False
    return row["modelError"] < row["scheduleError"] and row["modelError"] < row["officialError"]


def planned_arrival(row: dict) -> datetime:
    decision = parse_utc(row["decisionAt"])
    return decision + timedelta(seconds=row["features"]["scheduled_arrival_in_s"])


def see_text(row: dict, mode: str) -> tuple[str, str]:
    scheduled_in = row["features"]["scheduled_arrival_in_s"]
    speed = row["features"]["speed_mps"]
    motion = row["features"]["measured_motion_mps"]
    occupancy = row["features"]["occupancy_code"]
    nearby = row["features"]["nearby_vehicle_count"] or 0
    nearest = row["features"]["nearest_vehicle_distance_m"]
    noun = NOUN[mode]

    if scheduled_in is not None and scheduled_in <= -1:
        see_ru = f"плановое время уже прошло на {round_seconds(-scheduled_in)} с"
        see_en = f"the planned time is already {round_seconds(-scheduled_in)} s in the past"
    elif scheduled_in is not None and scheduled_in < 1:
        see_ru = "план прямо сейчас"
        see_en = "the plan is right now"
    else:
        see_ru = f"до плана {round_seconds(scheduled_in)} с"
        see_en = f"{round_seconds(scheduled_in)} s remain until the plan"

    parts_ru = [see_ru]
    parts_en = [see_en]
    if speed is not None:
        parts_ru.append(f"скорость {speed:.1f} м/с")
        parts_en.append(f"speed {speed:.1f} m/s")
    if motion is not None:
        parts_ru.append(f"по прошлой точке около {motion:.1f} м/с")
        parts_en.append(f"about {motion:.1f} m/s from the previous point")
    if occupancy is not None:
        parts_ru.append(OCCUPANCY_RU.get(int(occupancy), f"загрузка {int(occupancy)}"))
        parts_en.append(OCCUPANCY_EN.get(int(occupancy), f"occupancy {int(occupancy)}"))
    if nearby > 0:
        if nearby % 10 == 1 and nearby % 100 != 11:
            near_ru = f"рядом {nearby} машина маршрута"
        elif nearby % 10 in {2, 3, 4} and nearby % 100 not in {12, 13, 14}:
            near_ru = f"рядом {nearby} машины маршрута"
        else:
            near_ru = f"рядом {nearby} машин маршрута"
        near_en = (
            f"{nearby} vehicle of this route nearby"
            if nearby == 1
            else f"{nearby} vehicles of this route nearby"
        )
        if nearest is not None:
            near_ru += f", ближайшая в {round_seconds(nearest)} м"
            near_en += f", nearest {round_seconds(nearest)} m"
        parts_ru.append(near_ru)
        parts_en.append(near_en)

    standing = (speed is not None and speed < 1) or (speed is None and motion is not None and motion < 1)
    stand_ru = f" {noun['ruCap']} почти стоит." if standing else ""
    stand_en = f" {noun['enCap']} is almost standing." if standing else ""
    return (
        f"Модель видит: {', '.join(parts_ru)}.{stand_ru}",
        f"The model sees: {', '.join(parts_en)}.{stand_en}",
    )


def journal(
    story: dict,
    progress: list[dict],
    arrivals: list[dict],
    scored: list[dict],
    stops: list[dict],
    route_short_name: str,
    headsign: str,
    zone: ZoneInfo,
) -> list[dict]:
    names = {stop["stopId"]: stop["name"] for stop in stops}
    by_decision = {row["decisionAt"]: row for row in scored}
    events = []
    noun = NOUN[story["mode"]]

    def add(when: datetime, order: int, ru: str, en: str) -> None:
        events.append({"atMs": ms(when), "order": order, "ru": ru, "en": en})

    first = progress[0]
    first_at = parse_utc(first["decisionAt"])
    first_stop = first["enriched"]["schedule"]["nextStop"]["stopId"]
    first_delay = sample_delay(first)
    delay_ru = "неизвестна" if first_delay is None else f"{first_delay} с"
    delay_en = "unknown" if first_delay is None else f"{first_delay} s"
    add(
        first_at,
        0,
        (
            f"Маршрут {route_short_name}, {noun['ru']} {story['vehicleId']}, в сторону {headsign}. "
            f"Следующая остановка — {names[first_stop]}. Задержка {delay_ru}."
        ),
        (
            f"Route {route_short_name}, {noun['en']} {story['vehicleId']}, towards {headsign}. "
            f"Next stop: {names[first_stop]}. Delay {delay_en}."
        ),
    )

    previous_delay = first_delay
    previous_band = None if first_delay is None else delay_band(first_delay)
    previous_stop = first_stop
    for sample in progress:
        when = parse_utc(sample["decisionAt"])
        delay = sample_delay(sample)
        speed = sample["enriched"]["position"].get("speedMps")
        stop_id = sample["enriched"]["schedule"]["nextStop"]["stopId"]
        name = names[stop_id]
        if sample is not first:
            band = None if delay is None else delay_band(delay)
            recovered = previous_delay is not None and delay is not None and previous_delay > 0 and delay <= 0
            changed = (
                band != previous_band
                or (delay is not None and previous_delay is not None and abs(delay - previous_delay) >= 30)
                or stop_id != previous_stop
                or recovered
                or (delay is None) != (previous_delay is None)
            )
            if changed:
                delay_ru = signed_delay(delay, "ru")
                delay_en = signed_delay(delay, "en")
                standing = speed is not None and speed < 1
                if standing:
                    add(
                        when,
                        0,
                        f"{noun['ruCap']} почти стоит у {name}. Задержка {delay_ru}.",
                        f"{noun['enCap']} is almost standing at {name}. Delay {delay_en}.",
                    )
                elif recovered:
                    add(
                        when,
                        0,
                        f"Следующая — {name}. Задержка {delay_ru}: {noun['ru']} снова вовремя.",
                        f"Next stop: {name}. Delay {delay_en}: the {noun['en']} is back on time.",
                    )
                elif speed is None:
                    add(
                        when,
                        0,
                        f"Следующая — {name}. Задержка {delay_ru}.",
                        f"Next stop: {name}. Delay {delay_en}.",
                    )
                else:
                    add(
                        when,
                        0,
                        f"Следующая — {name}. Задержка {delay_ru}, скорость {speed:.1f} м/с.",
                        f"Next stop: {name}. Delay {delay_en}, speed {speed:.1f} m/s.",
                    )
            previous_delay = delay
            previous_band = band
            previous_stop = stop_id

        row = by_decision.get(sample["decisionAt"])
        if row is None:
            continue
        see_ru, see_en = see_text(row, story["mode"])
        add(when, 1, see_ru, see_en)

        delay = row["features"]["current_delay_s"]
        schedule_eta = row["scheduleEta"]
        if schedule_eta is not None and delay is not None and row["features"]["scheduled_arrival_in_s"] is not None:
            plan = planned_arrival(row)
            schedule_at = parse_utc(row["decisionAt"]) + timedelta(seconds=schedule_eta)
            add(
                when,
                2,
                (
                    f"Расписание с задержкой: план {clock(plan, zone)}, {noun['ru']} {delay_phrase(delay, 'ru')}, "
                    f"итог {clock(schedule_at, zone)}. Скорость и расстояние в эту формулу не входят."
                ),
                (
                    f"Schedule plus delay: plan {clock(plan, zone)}, the {noun['en']} is {delay_phrase(delay, 'en')}, "
                    f"result {clock(schedule_at, zone)}. Speed and distance are not in this formula."
                ),
            )

        model_at = parse_utc(row["decisionAt"]) + timedelta(seconds=row["modelEta"])
        official_at = None
        if row.get("officialEtaSeconds") is not None:
            official_at = parse_utc(row["decisionAt"]) + timedelta(seconds=row["officialEtaSeconds"])
        official_ru = "" if official_at is None else f" Официальный прогноз — {clock(official_at, zone)}."
        official_en = "" if official_at is None else f" The official forecast is {clock(official_at, zone)}."
        add(
            when,
            3,
            f"Модель даёт {names[row['stopId']]} в {clock(model_at, zone)}.{official_ru}",
            f"The model puts {names[row['stopId']]} at {clock(model_at, zone)}.{official_en}",
        )

    for arrival in arrivals:
        when = parse_utc(arrival["at"])
        if when < story["windowStart"] or when > story["windowEnd"]:
            continue
        name = names.get(arrival["stopId"], arrival["stopId"])
        add(when, 4, f"Прибыл на {name}.", f"Arrived at {name}.")
        earlier = [
            row
            for row in scored
            if row["stopId"] == arrival["stopId"] and parse_utc(row["decisionAt"]) <= when
        ]
        match = earlier[-1] if earlier and model_wins(earlier[-1]) else None
        if match is None:
            continue
        add(
            when,
            5,
            (
                f"Модель ошиблась на {match['modelError']:.1f} с, "
                f"расписание с задержкой — на {match['scheduleError']:.1f} с, "
                f"официальный прогноз — на {match['officialError']:.1f} с."
            ),
            (
                f"The model missed by {match['modelError']:.1f} s, "
                f"schedule plus delay by {match['scheduleError']:.1f} s, "
                f"and the official forecast by {match['officialError']:.1f} s."
            ),
        )

    events.sort(key=lambda item: (item["atMs"], item["order"]))
    kinds = {0: "status", 1: "see", 2: "schedule", 3: "forecast", 4: "arrival", 5: "compare"}
    return [
        {"atMs": item["atMs"], "kind": kinds[item["order"]], "ru": item["ru"], "en": item["en"]}
        for item in events
    ]


def build_story(story: dict, positions: list[dict], model_path: Path) -> dict:
    zone = ZoneInfo("Europe/Helsinki" if story["feedId"] == "hsl" else "America/New_York")
    stops, shape, route_short_name, headsign = read_gtfs(story["gtfs"], story["tripId"])
    progress = load_progress(
        story["progress"], story["vehicleId"], story["tripId"], story["windowStart"], story["windowEnd"]
    )
    arrivals = load_arrivals(story["arrivals"], story["vehicleId"], story["tripId"])
    scored = score_holdout(load_holdout(story["holdout"], story["vehicleId"], story["tripId"]), model_path)
    positions = stamp_processor_delay(positions, progress)
    timeline = next_stop_timeline(progress, arrivals, stops)
    story_stops = window_stops(stops, timeline)
    events = journal(story, progress, arrivals, scored, stops, route_short_name, headsign, zone)
    missing = [
        stop_id
        for stop_id in {row["enriched"]["schedule"]["nextStop"]["stopId"] for row in progress}
        if stop_id not in {stop["stopId"] for stop in stops}
    ]
    if missing:
        raise ValueError(f"{story['storyId']} next stops missing from GTFS: {missing}")
    fixture = {
        "storyId": story["storyId"],
        "feedId": story["feedId"],
        "mode": story["mode"],
        "labelRu": story["labelRu"],
        "labelEn": story["labelEn"],
        "timeZone": str(zone),
        "routeShortName": route_short_name,
        "vehicleId": story["vehicleId"],
        "headsign": headsign,
        "modelVersion": "eta-lgbm-v2",
        "playbackSpeed": 8,
        "startMs": positions[0]["atMs"],
        "endMs": positions[-1]["atMs"],
        "shape": clip_shape(shape, positions),
        "stops": [
            {
                "stopId": stop["stopId"],
                "name": stop["name"],
                "lat": stop["lat"],
                "lon": stop["lon"],
                "sequence": stop["sequence"],
            }
            for stop in story_stops
        ],
        "positions": positions,
        "nextStops": timeline,
        "events": events,
    }
    wins = sum(1 for row in scored if model_wins(row))
    print(
        f"{story['storyId']}: positions {len(positions)} stops {len(story_stops)} "
        f"events {len(events)} wins {wins}/{len(scored)} route {route_short_name} {headsign}"
    )
    return fixture


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", type=Path, default=MODEL_PATH)
    parser.add_argument("--story", default="all")
    args = parser.parse_args()

    selected = STORIES if args.story == "all" else [story for story in STORIES if story["storyId"] == args.story]
    if not selected:
        raise ValueError(f"Unknown story {args.story}")

    hsl = [story for story in selected if story["source"] == "hsl"]
    positions = extract_hsl_positions(hsl) if hsl else {}
    for story in selected:
        if story["source"] == "mbta":
            positions[story["storyId"]] = extract_boston_positions(story)

    STORY_DIR.mkdir(parents=True, exist_ok=True)
    for story in selected:
        fixture = build_story(story, positions[story["storyId"]], args.model)
        output = STORY_DIR / f"{story['storyId']}.json"
        output.write_text(json.dumps(fixture, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")


if __name__ == "__main__":
    main()
