"""Build the checked-in Helsinki bus story fixture for the map replay."""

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


HELSINKI = ZoneInfo("Europe/Helsinki")
VEHICLE_ID = "12/24"
TRIP_ID = "1070_20261130_Ke_1_0945"
ROUTE_ID = "1070"
OPERATOR = 12
VEHICLE_NUMBER = 24
WINDOW_START = datetime(2026, 12, 2, 8, 14, 40, tzinfo=timezone.utc)
WINDOW_END = datetime(2026, 12, 2, 8, 31, 12, tzinfo=timezone.utc)
TOPIC_MARK = "/bus/0012/00024/"


def parse_utc(value: str) -> datetime:
    return datetime.fromisoformat(value.replace("Z", "+00:00")).astimezone(timezone.utc)


def ms(value: datetime) -> int:
    return int(value.timestamp() * 1000)


def clock(value: datetime) -> str:
    rounded = datetime.fromtimestamp(round(value.timestamp()), timezone.utc)
    return rounded.astimezone(HELSINKI).strftime("%H:%M:%S")


def round_seconds(value: float) -> int:
    return int(math.floor(value + 0.5))


def delay_phrase(delay: int, locale: str) -> str:
    if delay == 0:
        return "вовремя" if locale == "ru" else "on time"
    if delay > 0:
        return f"опаздывает на {delay} с" if locale == "ru" else f"{delay} s late"
    ahead = abs(delay)
    return f"идёт на {ahead} с раньше" if locale == "ru" else f"{ahead} s early"


def load_progress(path: Path) -> list[dict]:
    rows = []
    with path.open(encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            if row["enriched"]["position"].get("vehicleId") == VEHICLE_ID:
                rows.append(row)
    if len(rows) < 2:
        raise ValueError("Expected minute progress samples for bus 12/24")
    return rows


def load_arrivals(path: Path) -> list[dict]:
    arrivals = []
    with path.open(encoding="utf-8") as stream:
        for line in stream:
            arrival = json.loads(line)["arrival"]
            if arrival.get("vehicleId") == VEHICLE_ID and arrival.get("tripId") == TRIP_ID:
                arrivals.append(arrival)
    return arrivals


def load_holdout(path: Path) -> list[dict]:
    rows = []
    with path.open(encoding="utf-8") as stream:
        for line in stream:
            row = json.loads(line)
            if row.get("vehicleId") == VEHICLE_ID and row.get("tripId") == TRIP_ID:
                rows.append(row)
    if not rows:
        raise ValueError("Holdout rows for bus 12/24 are missing")
    return rows


def read_gtfs(zip_path: Path) -> tuple[list[dict], list[list[float]]]:
    with zipfile.ZipFile(zip_path) as archive:
        trips = list(csv.DictReader(io.TextIOWrapper(archive.open("trips.txt"), encoding="utf-8-sig")))
        trip = next(row for row in trips if row["trip_id"] == TRIP_ID)
        shape_id = trip["shape_id"]
        stops = {
            row["stop_id"]: row
            for row in csv.DictReader(io.TextIOWrapper(archive.open("stops.txt"), encoding="utf-8-sig"))
        }
        stop_times = [
            row
            for row in csv.DictReader(io.TextIOWrapper(archive.open("stop_times.txt"), encoding="utf-8-sig"))
            if row["trip_id"] == TRIP_ID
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
        raise ValueError("Trip stops or shape are incomplete")
    return trip_stops, shape


def arrival_seconds(value: str) -> int:
    hours, minutes, seconds = (int(part) for part in value.split(":"))
    return hours * 3600 + minutes * 60 + seconds


def extract_positions(parquet_path: Path, cache_path: Path | None = None) -> list[dict]:
    if cache_path is not None and cache_path.exists():
        cached = json.loads(cache_path.read_text(encoding="utf-8"))
        if len(cached) >= 30:
            return cached
    parquet = pq.ParquetFile(parquet_path)
    positions = []
    seen = set()
    for batch in parquet.iter_batches(batch_size=50_000, columns=["topic", "payload"]):
        topics = batch.column(0)
        payloads = batch.column(1)
        for index in range(batch.num_rows):
            topic = topics[index].as_py()
            if TOPIC_MARK not in topic:
                continue
            message = json.loads(payloads[index].as_py())
            point = message.get("VP")
            if not point or point.get("oper") != OPERATOR or point.get("veh") != VEHICLE_NUMBER:
                continue
            if str(point.get("route")) != ROUTE_ID:
                continue
            observed = parse_utc(point["tst"])
            if observed < WINDOW_START or observed > WINDOW_END:
                continue
            key = point["tst"]
            if key in seen:
                continue
            seen.add(key)
            delay = point.get("dl")
            positions.append(
                {
                    "atMs": ms(observed),
                    "lat": float(point["lat"]),
                    "lon": float(point["long"]),
                    "delaySec": None if delay is None else -int(delay),
                    "speedMps": None if point.get("spd") is None else float(point["spd"]),
                    "bearing": None if point.get("hdg") is None else float(point["hdg"]),
                }
            )
    positions.sort(key=lambda row: row["atMs"])
    if len(positions) < 30:
        raise ValueError(f"Too few archived positions for bus 12/24: {len(positions)}")
    if cache_path is not None:
        cache_path.parent.mkdir(parents=True, exist_ok=True)
        cache_path.write_text(json.dumps(positions), encoding="utf-8")
    return positions


def score_holdout(rows: list[dict], model_path: Path) -> list[dict]:
    booster = lgb.Booster(model_file=str(model_path))
    names = booster.feature_name()
    scored = []
    for row in rows:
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
            # Advance only when the next minute sample agrees the vehicle has moved on.
            if upcoming is not None and upcoming != current:
                current = upcoming
        if current and (not timeline or timeline[-1]["stopId"] != current):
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


def journal(progress: list[dict], arrivals: list[dict], scored: list[dict], stops: list[dict]) -> list[dict]:
    names = {stop["stopId"]: stop["name"] for stop in stops}
    by_decision = {row["decisionAt"]: row for row in scored}
    events = []

    def add(when: datetime, order: int, ru: str, en: str) -> None:
        events.append({"atMs": ms(when), "order": order, "ru": ru, "en": en})

    first = progress[0]
    first_at = parse_utc(first["decisionAt"])
    first_stop = first["enriched"]["schedule"]["nextStop"]["stopId"]
    first_delay = first["enriched"]["position"]["delaySec"]
    add(
        first_at,
        0,
        f"Маршрут 70, автобус 12/24, в сторону Malmi. Следующая остановка — {names[first_stop]}. Задержка {first_delay} с.",
        f"Route 70, bus 12/24, towards Malmi. Next stop: {names[first_stop]}. Delay {first_delay} s.",
    )

    previous_delay = first_delay
    previous_band = delay_band(first_delay)
    previous_stop = first_stop
    for sample in progress:
        when = parse_utc(sample["decisionAt"])
        delay = sample["enriched"]["position"]["delaySec"]
        speed = sample["enriched"]["position"]["speedMps"]
        stop_id = sample["enriched"]["schedule"]["nextStop"]["stopId"]
        name = names[stop_id]
        if sample is not first:
            band = delay_band(delay)
            recovered = previous_delay > 0 and delay <= 0
            if band != previous_band or abs(delay - previous_delay) >= 30 or stop_id != previous_stop or recovered:
                delay_ru = signed_delay(delay, "ru")
                delay_en = signed_delay(delay, "en")
                if speed is not None and speed < 1:
                    add(
                        when,
                        0,
                        f"Автобус почти стоит у {name}. Задержка {delay_ru}.",
                        f"The bus is almost standing at {name}. Delay {delay_en}.",
                    )
                elif recovered:
                    add(
                        when,
                        0,
                        f"Следующая — {name}. Задержка {delay_ru}: автобус снова вовремя.",
                        f"Next stop: {name}. Delay {delay_en}: the bus is back on time.",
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
        plan = planned_arrival(row)
        delay = row["features"]["current_delay_s"]
        schedule_eta = row["scheduleEta"]
        schedule_at = parse_utc(row["decisionAt"]) + timedelta(seconds=schedule_eta)
        model_at = parse_utc(row["decisionAt"]) + timedelta(seconds=row["modelEta"])
        official_at = None
        if row.get("officialEtaSeconds") is not None:
            official_at = parse_utc(row["decisionAt"]) + timedelta(seconds=row["officialEtaSeconds"])
        speed = row["features"]["speed_mps"]
        motion = row["features"]["measured_motion_mps"]
        scheduled_in = row["features"]["scheduled_arrival_in_s"]

        if scheduled_in is not None and scheduled_in <= -1:
            see_ru = f"плановое время уже прошло на {round_seconds(-scheduled_in)} с"
            see_en = f"the planned time is already {round_seconds(-scheduled_in)} s in the past"
        elif scheduled_in is not None and scheduled_in < 1:
            see_ru = "план прямо сейчас"
            see_en = "the plan is right now"
        else:
            see_ru = f"до плана {round_seconds(scheduled_in)} с"
            see_en = f"{round_seconds(scheduled_in)} s remain until the plan"
        motion_ru = ""
        motion_en = ""
        if motion is not None:
            motion_ru = f", по прошлой точке около {motion:.1f} м/с"
            motion_en = f", about {motion:.1f} m/s from the previous point"
        stand_ru = " Автобус почти стоит." if speed is not None and speed < 1 else ""
        stand_en = " The bus is almost standing." if speed is not None and speed < 1 else ""
        add(
            when,
            1,
            f"Модель видит: {see_ru}, скорость {speed:.1f} м/с{motion_ru}.{stand_ru}",
            f"The model sees: {see_en}, speed {speed:.1f} m/s{motion_en}.{stand_en}",
        )
        add(
            when,
            2,
            f"Расписание с задержкой: план {clock(plan)}, автобус {delay_phrase(delay, 'ru')}, итог {clock(schedule_at)}. Скорость и расстояние в эту формулу не входят.",
            f"Schedule plus delay: plan {clock(plan)}, the bus is {delay_phrase(delay, 'en')}, result {clock(schedule_at)}. Speed and distance are not in this formula.",
        )
        official_ru = "" if official_at is None else f" Официальный прогноз — {clock(official_at)}."
        official_en = "" if official_at is None else f" The official forecast is {clock(official_at)}."
        add(
            when,
            3,
            f"Модель даёт {names[row['stopId']]} в {clock(model_at)}.{official_ru}",
            f"The model puts {names[row['stopId']]} at {clock(model_at)}.{official_en}",
        )

    for arrival in arrivals:
        when = parse_utc(arrival["at"])
        if when < WINDOW_START or when > WINDOW_END:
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


def signed_delay(delay: int, locale: str) -> str:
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


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--archive", type=Path, default=Path(r"D:\TransitPulse\archive\hsl\2026-12-02\hsl-20261202T08Z-0.parquet"))
    parser.add_argument("--gtfs", type=Path, default=Path(r"D:\TransitPulse\gtfs\hsl\2026-12-01T1431Z.zip"))
    parser.add_argument("--progress", type=Path, default=Path("artifacts/eta-city-experiment/replays/helsinki-holdout/progress.jsonl"))
    parser.add_argument("--arrivals", type=Path, default=Path("artifacts/eta-city-experiment/replays/helsinki-holdout/arrivals.jsonl"))
    parser.add_argument("--holdout", type=Path, default=Path("artifacts/eta-city-experiment/datasets-entur60/helsinki-holdout/rows.jsonl"))
    parser.add_argument("--model", type=Path, default=Path("artifacts/eta-city-experiment/model-v2-entur60/model.txt"))
    parser.add_argument("--output", type=Path, default=Path("web/src/map/helsinkiBusStory.json"))
    args = parser.parse_args()

    stops, shape = read_gtfs(args.gtfs)
    progress = load_progress(args.progress)
    arrivals = load_arrivals(args.arrivals)
    scored = score_holdout(load_holdout(args.holdout), args.model)
    positions = extract_positions(
        args.archive,
        Path("artifacts/eta-city-experiment/replays/helsinki-bus-story-positions.json"),
    )
    timeline = next_stop_timeline(progress, arrivals, stops)
    story_stops = window_stops(stops, timeline)
    events = journal(progress, arrivals, scored, stops)
    fixture = {
        "timeZone": "Europe/Helsinki",
        "routeShortName": "70",
        "vehicleId": VEHICLE_ID,
        "headsign": "Malmi",
        "modelVersion": "eta-lgbm-v2",
        "playbackSpeed": 8,
        "startMs": positions[0]["atMs"],
        "endMs": positions[-1]["atMs"],
        "shape": clip_shape(shape, positions),
        "stops": [
            {"stopId": stop["stopId"], "name": stop["name"], "lat": stop["lat"], "lon": stop["lon"], "sequence": stop["sequence"]}
            for stop in story_stops
        ],
        "positions": positions,
        "nextStops": timeline,
        "events": events,
    }
    args.output.write_text(json.dumps(fixture, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    wins = sum(1 for row in scored if model_wins(row))
    print(f"positions {len(positions)} stops {len(story_stops)} events {len(events)} wins {wins}/{len(scored)}")
    for row in scored:
        print(
            row["decisionAt"],
            row["stopId"],
            f"model {row['modelEta']:.1f}",
            f"err {row['modelError']:.1f}/{None if row['scheduleError'] is None else round(row['scheduleError'], 1)}/{None if row['officialError'] is None else round(row['officialError'], 1)}",
            "win" if model_wins(row) else "skip",
        )


if __name__ == "__main__":
    main()
