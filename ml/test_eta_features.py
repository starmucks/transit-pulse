import json
import unittest
from collections import Counter
from datetime import datetime, timedelta, timezone
from pathlib import Path
from unittest.mock import patch
from zoneinfo import ZoneInfo

from build_eta_features import Neighbors, Sample, feature_rows, position_features
from eta_context import CITIES, ContextValue, context_features, decode_weather, load_calendar


UTC = timezone.utc
TIME = datetime(2026, 11, 26, 13, tzinfo=UTC)
SCHEMA = json.loads(Path(__file__).with_name("eta_feature_schema.json").read_text(encoding="utf-8"))


def progress(vehicle, *, time=TIME, observed=None, received=None, feed="mbta", route="1", direction=0, lon=-71.0589, speed=None):
    observed = observed or time
    received = received or time
    return {
        "decisionAt": time.isoformat(),
        "enriched": {
            "position": {
                "feedId": feed, "vehicleId": vehicle, "lat": 42.36, "lon": lon,
                "observedAt": observed.isoformat(), "ingestedAt": received.isoformat(),
                "speedMps": speed, "delaySec": None,
            },
            "schedule": {
                "tripId": "trip", "routeId": route, "directionId": direction,
                "serviceDate": "2026-11-26", "alongRouteMetres": 100,
                "nextStop": {"stopId": "A", "stopSequence": 7, "arrivalSeconds": 28890},
            },
            "delaySec": 10,
        },
    }


class CausalTrafficTests(unittest.TestCase):
    def test_future_or_late_receipt_cannot_populate_neighbors(self):
        target = Sample.from_row(progress("target"))
        prior = TIME - timedelta(seconds=30)
        next_time = TIME + timedelta(seconds=10)
        fleet = [
            progress("valid", time=prior, speed=4),
            progress("valid", time=prior, observed=next_time, speed=100),
            progress("late", time=prior, received=next_time, speed=200),
            progress("other-direction", time=prior, direction=1, speed=300),
            progress("other-city", time=prior, feed="hsl", speed=300),
            progress("stale", time=TIME - timedelta(seconds=121), speed=400),
            progress("far", time=prior, lon=-70.9, speed=500),
            progress("target"),
        ]
        observed = Neighbors(map(Sample.from_row, fleet)).at(target)
        self.assertEqual(1, observed["nearby_vehicle_count"])
        self.assertEqual(4, observed["nearby_speed_mps"])

    def test_new_route_replaces_prior_route_and_stale_updates_do_not_replace_newer(self):
        prior = TIME - timedelta(seconds=60)
        mid = TIME - timedelta(seconds=30)
        target = Sample.from_row(progress("target"))
        fleet = [
            progress("changed", time=prior, speed=4),
            progress("changed", time=mid, route="2", speed=100),
            progress("changed", time=TIME, observed=prior, speed=200),
        ]
        observed = Neighbors(map(Sample.from_row, fleet)).at(target)
        self.assertEqual(0, observed["nearby_vehicle_count"])
        self.assertIsNone(observed["nearest_vehicle_distance_m"])

    def test_motion_uses_a_previous_position_from_the_same_trip(self):
        prior = TIME - timedelta(seconds=30)
        future = TIME + timedelta(seconds=20)
        target = Sample.from_row(progress("target", lon=-71.0580))
        fleet = [progress("target", time=prior), progress("target", lon=-71.0580), progress("target", time=future, lon=-71.01)]
        motion = Neighbors(map(Sample.from_row, fleet)).at(target)["measured_motion_mps"]
        self.assertAlmostEqual(2.46, motion, delta=0.1)

    def test_target_received_after_the_decision_is_rejected(self):
        row = progress("target", received=TIME + timedelta(milliseconds=1))
        with self.assertRaisesRegex(ValueError, "not available"):
            position_features(row, Sample.from_row(row), UTC)


class CausalContextTests(unittest.TestCase):
    def test_weather_requires_observation_and_receipt_and_expires(self):
        previous = TIME - timedelta(minutes=30)
        future = TIME + timedelta(seconds=1)
        weather = [
            ContextValue(previous, previous, TIME + timedelta(minutes=30), {"temperature_c": 4}),
            ContextValue(previous, future, future + timedelta(hours=1), {"temperature_c": 99}),
            ContextValue(future, TIME, TIME + timedelta(hours=1), {"temperature_c": 100}),
        ]
        self.assertEqual(4, context_features(weather, {}, TIME)["temperature_c"])
        expired = TIME + timedelta(hours=2)
        self.assertIsNone(context_features(weather, {}, expired)["temperature_c"])

    def test_weather_matches_city_coordinates_and_validates_units(self):
        sample = [
            {"latitude": coords[1], "longitude": coords[2], "utc_offset_seconds": 0,
             "current": {"time": "2026-11-26T13:00", "temperature_2m": index},
             "current_units": {"temperature_2m": "\u00b0C"}}
            for index, coords in enumerate(CITIES.values())
        ]
        self.assertEqual(2, decode_weather(json.dumps(sample), "mbta", TIME).value["temperature_c"])
        sample[2]["current_units"]["temperature_2m"] = "\u00b0F"
        with self.assertRaisesRegex(ValueError, "weather unit"):
            decode_weather(json.dumps(sample), "mbta", TIME)

    def test_calendar_keeps_known_zero_and_ignores_future_revisions(self):
        past, future = TIME - timedelta(hours=1), TIME + timedelta(seconds=1)
        base = {"feedId": "mbta", "availableAt": past.isoformat(), "validFrom": past.isoformat(),
                "validTo": (TIME + timedelta(hours=1)).isoformat()}
        events = [
            {**base, "kind": "active_city_events", "value": 0},
            {**base, "kind": "active_city_events", "value": 5, "availableAt": future.isoformat()},
            {**base, "kind": "public_holiday", "value": True, "availableAt": future.isoformat()},
            {**base, "kind": "public_holiday", "value": True, "feedId": "hsl"},
        ]
        with patch("eta_context.rows", return_value=iter(events)):
            calendar = load_calendar("calendar", "mbta")
        self.assertEqual(0, context_features([], calendar, TIME)["active_city_events"])
        self.assertIsNone(context_features([], calendar, TIME)["public_holiday"])
        self.assertEqual(5, context_features([], calendar, future)["active_city_events"])
        self.assertIs(context_features([], calendar, future)["public_holiday"], True)


class SharedFeatureContractTests(unittest.TestCase):
    def test_all_three_cities_share_the_schema_and_keep_labels_outside_features(self):
        arrival = TIME + timedelta(minutes=1)
        arrivals = {("trip", "2026-11-26", "A", 7, "target"): {arrival}}
        local_hours = {"hsl": 15, "entur-sky": 14, "mbta": 8}
        for feed, (zone, _, _) in CITIES.items():
            with self.subTest(feed=feed):
                counts = Counter()
                row, = feature_rows([progress("target", feed=feed)], arrivals, [], {}, ZoneInfo(zone), counts)
                self.assertEqual(set(SCHEMA["features"]), set(row["features"]))
                self.assertEqual(60, row["label"]["etaSeconds"])
                self.assertEqual(local_hours[feed] * 3600, row["features"]["local_second_of_day"])
                self.assertEqual(10, row["features"]["current_delay_s"])
                self.assertIsNone(row["features"]["speed_mps"])
                self.assertIsNone(row["features"]["active_city_events"])
                self.assertEqual(1, counts["labeled"])

    def test_appending_future_inputs_does_not_change_the_dataset_row(self):
        zone = ZoneInfo("America/New_York")
        arrival = TIME + timedelta(minutes=1)
        arrivals = {("trip", "2026-11-26", "A", 7, "target"): {arrival}}
        future = TIME + timedelta(seconds=1)
        end = TIME + timedelta(hours=1)
        current = [progress("target")]
        before, = feature_rows(current, arrivals, [], {}, zone, Counter())
        after, = feature_rows(
            [*current, progress("later-vehicle", time=future, speed=40)],
            arrivals,
            [ContextValue(future, TIME, end, {"temperature_c": 50})],
            {"public_holiday": [ContextValue(future, TIME, end, True)]},
            zone,
            Counter(),
        )
        self.assertEqual(before, after)


if __name__ == "__main__":
    unittest.main()
