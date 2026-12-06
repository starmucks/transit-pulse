import unittest

from export_eta_onnx import encode


FIELDS = {
    "delay": {"type": "number", "missing": "null"},
    "sequence": {"type": "integer", "missing": "required"},
    "holiday": {"type": "boolean", "missing": "null"},
}


class FeatureEncodingTests(unittest.TestCase):
    def test_orders_by_schema_and_distinguishes_false_zero_and_missing(self):
        stored = {"holiday": False, "sequence": 0, "delay": None}
        self.assertEqual([None, 0.0, 0.0], encode(stored, FIELDS))
        self.assertEqual([0.0, 1.0, 1.0], encode({"delay": 0, "sequence": 1, "holiday": True}, FIELDS))

    def test_rejects_bad_types_and_required_null(self):
        valid = {"delay": 0, "sequence": 1, "holiday": None}
        for key, value in (("delay", float("inf")), ("sequence", 1.0), ("holiday", 1), ("sequence", None)):
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                encode({**valid, key: value}, FIELDS)
        with self.assertRaisesRegex(ValueError, "schema"):
            encode({**valid, "unknown": None}, FIELDS)


if __name__ == "__main__":
    unittest.main()
