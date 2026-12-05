import unittest
from datetime import date, datetime, timedelta, timezone
from unittest.mock import patch
from zoneinfo import ZoneInfo

from evaluate_hsl_baselines import ambiguous_targets, horizon, load_snapshots, official_at, summarize
from evaluation_split import Split, eligible_hours_digest, select_split, service_time, trip_start


UTC = timezone.utc
STOP = ("trip", "2026-11-27", "42", 8)


class OfficialForecastTests(unittest.TestCase):
    def test_receipt_time_and_full_snapshot_replacement(self):
        first = datetime(2026, 11, 27, 8, tzinfo=UTC)
        withdrawn, later = first + timedelta(minutes=1), first + timedelta(minutes=2)
        snapshots = {first: {STOP: 100}, withdrawn: {}, later: {STOP: 120}}
        receipts = sorted(snapshots)
        coverage = Split(first, first + timedelta(hours=1), frozenset())
        self.assertIsNone(official_at(first - timedelta(milliseconds=1), STOP, receipts, snapshots, coverage))
        self.assertEqual(100, official_at(first, STOP, receipts, snapshots, coverage))
        self.assertIsNone(official_at(later - timedelta(milliseconds=1), STOP, receipts, snapshots, coverage))
        self.assertEqual(120, official_at(later, STOP, receipts, snapshots, coverage))

    def test_forecast_does_not_cross_a_split_or_coverage_gap(self):
        first = datetime(2026, 11, 27, 8, tzinfo=UTC)
        cut = first + timedelta(hours=1)
        decision = first + timedelta(hours=2)
        snapshots = {first: {STOP: 100}}
        holdout = Split(cut, first + timedelta(hours=4), frozenset())
        gapped = Split(first, first + timedelta(hours=4), frozenset({cut}))
        self.assertIsNone(official_at(decision, STOP, [first], snapshots, holdout))
        self.assertIsNone(official_at(decision, STOP, [first], snapshots, gapped))

    def test_conflicting_predictions_are_unavailable(self):
        received = datetime(2026, 11, 27, 8, tzinfo=UTC)
        stop = dict(zip(("tripId", "serviceDate", "stopId", "stopSequence"), STOP))
        exports = [
            {"availableAt": received.isoformat(), "publishedUnixSeconds": int(received.timestamp()),
             "stop": stop, "predictedUnixSeconds": value}
            for value in (100, 120, 100)
        ]
        with patch("evaluate_hsl_baselines.rows", return_value=iter(exports)):
            receipts, snapshots = load_snapshots(None, {STOP}, 1)
        coverage = Split(received, received + timedelta(hours=1), frozenset())
        self.assertIsNone(official_at(received, STOP, receipts, snapshots, coverage))

    def test_future_publication_and_missing_snapshots_fail_validation(self):
        received = datetime(2026, 11, 27, 8, tzinfo=UTC)
        exports = [{"availableAt": received.isoformat(), "publishedUnixSeconds": int(received.timestamp()) + 1}]
        with patch("evaluate_hsl_baselines.rows", return_value=iter(exports)), self.assertRaisesRegex(ValueError, "exceeds"):
            load_snapshots(None, {STOP}, 1)
        with patch("evaluate_hsl_baselines.rows", return_value=iter(())), self.assertRaisesRegex(ValueError, "every"):
            load_snapshots(None, {STOP}, 1)

    def test_mae_uses_only_paired_examples(self):
        actual = summarize([(10, 20), (30, 40), (1000, None), (None, 1000)])
        self.assertEqual(4, actual["eligible"])
        self.assertEqual(3, actual["schedule_plus_delay_available"])
        self.assertEqual(3, actual["official_hsl_available"])
        self.assertEqual(2, actual["paired"])
        self.assertEqual(20, actual["schedule_plus_delay_paired_mae_seconds"])
        self.assertEqual(30, actual["official_hsl_paired_mae_seconds"])
        self.assertIsNone(summarize([(1, None)])["official_hsl_paired_mae_seconds"])

    def test_two_replay_vehicles_make_the_official_target_ambiguous(self):
        when = datetime(2026, 11, 27, 8, tzinfo=UTC)
        other = (*STOP[:3], 12)
        arrivals = {(*STOP, "v1", when): when, (*STOP, "v2", when): when, (*other, "v1", when): when}
        self.assertEqual({STOP}, ambiguous_targets(arrivals))

    def test_horizon_boundaries(self):
        self.assertEqual("0–2 min", horizon(119.999))
        self.assertEqual("2–5 min", horizon(120))
        self.assertEqual("20–30 min", horizon(1800))
        with self.assertRaises(ValueError):
            horizon(1800.001)


class EvaluationSplitTests(unittest.TestCase):
    def setUp(self):
        self.cut = datetime(2026, 11, 28, tzinfo=UTC)
        self.splits = {
            "train": Split(self.cut - timedelta(weeks=3), self.cut, frozenset()),
            "holdout": Split(self.cut, self.cut + timedelta(weeks=1), frozenset()),
        }

    def test_trip_and_label_availability_cannot_cross_the_boundary(self):
        before = self.cut - timedelta(seconds=2)
        after = self.cut + timedelta(seconds=2)
        self.assertEqual("train", select_split(self.splits, before, before, before, before + timedelta(seconds=1), before + timedelta(seconds=1)))
        self.assertIsNone(select_split(self.splits, before, before, before, before + timedelta(seconds=1), self.cut))
        self.assertIsNone(select_split(self.splits, before, self.cut, self.cut, after, after))
        self.assertEqual("holdout", select_split(self.splits, self.cut, self.cut, self.cut, after, after))
        self.assertIsNone(select_split(self.splits, self.cut, before, self.cut, after, after))
        with self.assertRaisesRegex(ValueError, "non-causal"):
            select_split(self.splits, self.cut, after, self.cut, after, after)

    def test_excluded_archive_hour_between_observation_and_label(self):
        first = self.cut - timedelta(hours=4)
        excluded = first + timedelta(hours=1)
        split = Split(first, self.cut, frozenset({excluded}))
        self.assertTrue(split.covers(first, excluded - timedelta(milliseconds=1)))
        self.assertFalse(split.covers(first, excluded + timedelta(hours=1)))

    def test_frozen_hash_changes_if_a_gap_moves(self):
        start = self.cut
        original = eligible_hours_digest(start, 3, {start + timedelta(hours=1)})
        shifted = eligible_hours_digest(start, 3, {start + timedelta(hours=2)})
        self.assertNotEqual(original, shifted)

    def test_gtfs_time_after_midnight_uses_the_service_day(self):
        zone = ZoneInfo("Europe/Helsinki")
        departure = trip_start("1/0/20261127/26:00:00", date(2026, 11, 27), zone)
        self.assertEqual(self.cut, departure)
        with self.assertRaisesRegex(ValueError, "service date"):
            trip_start("1/0/20261128/26:00:00", date(2026, 11, 27), zone)
        self.assertEqual(datetime(2026, 3, 28, 21, tzinfo=UTC), service_time(date(2026, 3, 29), 0, zone))


if __name__ == "__main__":
    unittest.main()
