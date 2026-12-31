"""A malformed judgment must not become semantic approval."""

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from probe_reply_entailment import parse_judgment, summarize


class EntailmentProbeTests(unittest.TestCase):
    def test_only_strict_boolean_judgments_are_accepted(self):
        self.assertIs(parse_judgment('{"supported":true}'), True)
        self.assertIs(parse_judgment('{"supported":false}'), False)
        for raw in [
            '{"supported":"true"}',
            '{"supported":1}',
            '{"supported":null}',
            '{"supported":true,"supported":false}',
            '{"supported":true,"reason":"extra"}',
            '[["supported",true]]',
            "{}",
        ]:
            with self.subTest(raw=raw), self.assertRaises(ValueError):
                parse_judgment(raw)

    def test_invalid_outputs_remain_in_total_and_cannot_count_as_correct(self):
        metrics = summarize(
            [
                {"expected": True, "judgment": True},
                {"expected": False, "judgment": None},
                {"expected": True, "judgment": None},
            ]
        )
        self.assertEqual(3, metrics["total"])
        self.assertEqual(1, metrics["valid"])
        self.assertEqual(1, metrics["correct"])

    def test_false_acceptances_are_distinct_from_false_rejections(self):
        metrics = summarize(
            [
                {"expected": False, "judgment": True},
                {"expected": True, "judgment": False},
            ]
        )
        self.assertEqual(1, metrics["false_acceptances"])
        self.assertEqual(1, metrics["false_rejections"])
        self.assertEqual(0, metrics["correct"])
