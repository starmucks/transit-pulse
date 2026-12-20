import unittest
from datetime import datetime, timedelta, timezone

from build_eta_experiment_rows import training_role, transport_mode
from evaluation_split import Split
from official_eta import entur_versions, unique_call, versioned_lookup
from prepare_eta_experiment import CITY_WINDOWS, WINDOWS
from train_eta_model import comparison, evaluate, experiment_version, schedule_baseline


UTC = timezone.utc
TIME = datetime(2026, 12, 2, 8, tzinfo=UTC)
TRIP = ("trip", "2026-12-02")
KEY = (*TRIP, "stop", 7)


class ExperimentSplitTests(unittest.TestCase):
    def test_tuning_keeps_trips_and_arrival_receipts_out_of_fit(self):
        test = datetime(2026, 11, 28, tzinfo=UTC)
        tune = test - timedelta(weeks=1)
        before, after = tune - timedelta(seconds=2), tune + timedelta(seconds=2)
        splits = {
            "train_candidate": Split(test - timedelta(weeks=3), test, frozenset()),
            "holdout_candidate": Split(test, test + timedelta(weeks=1), frozenset()),
        }
        self.assertEqual("fit", training_role(splits, before, before, before, before + timedelta(seconds=1), before + timedelta(seconds=1)))
        self.assertIsNone(training_role(splits, before, before, before, before + timedelta(seconds=1), tune))
        self.assertIsNone(training_role(splits, before, tune, tune, after, after))
        self.assertEqual("tune", training_role(splits, tune, tune, tune, after, after))
        self.assertEqual("holdout", training_role(splits, test, test, test, test + timedelta(seconds=1), test + timedelta(seconds=1)))

    def test_normalizes_standard_and_extended_transport_modes(self):
        self.assertEqual("bus", transport_mode(3))
        self.assertEqual("bus", transport_mode(704))
        self.assertEqual("metro", transport_mode(401))
        self.assertEqual("tram", transport_mode(901))


class OfficialForecastTests(unittest.TestCase):
    def test_repeated_stop_requires_a_consistent_sequence(self):
        calls = [("stop", 1), ("stop", 7), ("other", 9)]
        self.assertIsNone(unique_call(calls, "stop", None))
        self.assertIsNone(unique_call(calls, "stop", 9))
        self.assertEqual(("stop", 7), unique_call(calls, "stop", 7))
        self.assertEqual(("other", 9), unique_call(calls, "", 9))

    def test_entur_update_is_trip_specific_and_receipt_gated(self):
        coverage = Split(TIME, TIME + timedelta(hours=1), frozenset())
        initial = TIME + timedelta(seconds=5)
        later = TIME + timedelta(seconds=65)
        cancelled = TIME + timedelta(seconds=90)
        snapshots = {initial: {KEY: 100}, cancelled: {}}
        versions = {TRIP: ([initial, cancelled], snapshots)}
        self.assertIsNone(versioned_lookup(versions, TIME, KEY, coverage))
        self.assertEqual(100, versioned_lookup(versions, later, KEY, coverage))
        self.assertIsNone(versioned_lookup(versions, cancelled, KEY, coverage))
        self.assertIsNone(versioned_lookup({TRIP: ([initial], snapshots)},
                                            initial + timedelta(minutes=3, milliseconds=1), KEY, coverage))

    def test_entur_complete_journey_uses_expected_arrival_and_cancellation(self):
        for cancel, expected in (("false", {KEY: (TIME + timedelta(minutes=5)).timestamp()}), ("true", {})):
            body = f"""<Siri xmlns="http://www.siri.org.uk/siri">
            <EstimatedTimetableDelivery><ResponseTimestamp>{TIME.isoformat()}</ResponseTimestamp>
            <EstimatedJourneyVersionFrame><EstimatedVehicleJourney>
            <RecordedAtTime>{TIME.isoformat()}</RecordedAtTime>
            <FramedVehicleJourneyRef><DataFrameRef>{TRIP[1]}</DataFrameRef>
            <DatedVehicleJourneyRef>{TRIP[0]}</DatedVehicleJourneyRef></FramedVehicleJourneyRef>
            <Cancellation>{cancel}</Cancellation><IsCompleteStopSequence>true</IsCompleteStopSequence>
            <EstimatedCalls><EstimatedCall><StopPointRef>stop</StopPointRef><Order>7</Order>
            <ExpectedArrivalTime>{(TIME + timedelta(minutes=5)).isoformat()}</ExpectedArrivalTime>
            </EstimatedCall></EstimatedCalls></EstimatedVehicleJourney></EstimatedJourneyVersionFrame>
            </EstimatedTimetableDelivery></Siri>"""
            actual = entur_versions([(TIME, body)], {KEY}, {"trip": [("stop", 7)]})
            self.assertEqual(expected, actual[TRIP][TIME])


class PairedMetricsTests(unittest.TestCase):
    def test_coverage_and_maes_keep_the_same_rows_for_all_three_methods(self):
        metrics = comparison([(10, 20, 75), (20, 10, None), (120, None, 10)])
        self.assertEqual({"model": 3, "schedule_plus_delay": 2, "official": 2}, metrics["available"])
        self.assertEqual(1, metrics["paired"]["model"]["samples"])
        self.assertEqual(3, metrics["model_all"]["samples"])
        self.assertEqual(10, metrics["paired"]["model"]["mae_seconds"])
        self.assertEqual(0, metrics["paired"]["official"]["share_within_one_minute"])
        self.assertEqual(2, metrics["model_schedule_pair"]["model"]["samples"])

    def test_reports_city_mode_and_horizon(self):
        features = {"scheduled_arrival_in_s": 100, "current_delay_s": 10}
        row = {"feedId": "hsl", "mode": "bus", "features": features, "label": {"etaSeconds": 120}, "officialEtaSeconds": 70}
        groups = evaluate([row], [110])
        self.assertEqual(1, groups["city/hsl/mode/bus"]["paired"]["model"]["samples"])
        self.assertEqual(50, groups["horizon/2–5 min"]["paired"]["official"]["mae_seconds"])
        self.assertIsNone(schedule_baseline({**features, "current_delay_s": None}))


class CityExperimentTests(unittest.TestCase):
    def test_city_windows_keep_v1_helsinki_bounds_and_drop_the_short_boston_slice(self):
        v1 = {name: (feed, start, end) for name, feed, start, end in WINDOWS}
        city = {name: (feed, start, end) for name, feed, start, end in CITY_WINDOWS}
        for name in ("helsinki-week1", "helsinki-week2", "helsinki-week3", "helsinki-holdout", "boston-holdout", "bergen-holdout"):
            self.assertEqual(v1[name], city[name])
        self.assertNotIn("boston-week3", city)
        self.assertEqual(("mbta", "2026-11-23T13:00", "2026-11-23T14:00"), city["boston-tune-1123"])
        self.assertNotIn("boston-tune-1126", city)
        self.assertNotIn("boston-tune-1127", city)
        self.assertTrue(any(feed == "entur-sky" and start < "2026-11-21" for feed, start, _ in city.values()))

    def test_city_training_requires_the_v2_plan_and_all_three_feeds(self):
        self.assertEqual(("eta-lgbm-v1", None), experiment_version({}))
        self.assertEqual(
            ("eta-lgbm-v2", frozenset({"hsl", "mbta", "entur-sky"})),
            experiment_version({"version": "eta-lgbm-v2", "train_cities": ["hsl", "mbta", "entur-sky"]}),
        )
        with self.assertRaises(ValueError):
            experiment_version({"version": "eta-lgbm-v2", "train_cities": ["hsl", "mbta"]})


if __name__ == "__main__":
    unittest.main()
