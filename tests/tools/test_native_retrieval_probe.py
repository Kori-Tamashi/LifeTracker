"""A footprint qualification cannot hide missing vectors, recall or isolation failures."""

import math
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from probe_native_retrieval import comparison, retrieval_gate


class NativeRetrievalProbeTests(unittest.TestCase):
    def test_comparison_requires_exact_tokens_and_preserved_vectors(self):
        vector = [1.0] + [0.0] * 1023
        reference = {"tokens": [[0, 10, 2]], "vectors": [vector]}
        self.assertTrue(comparison(reference, reference, 1)["passed"])
        self.assertFalse(comparison(reference, {**reference, "tokens": [[0, 11, 2]]}, 1)["passed"])
        altered = [0.998, math.sqrt(1 - 0.998**2)] + [0.0] * 1022
        self.assertFalse(comparison(reference, {**reference, "vectors": [altered]}, 1)["passed"])
        with self.assertRaises(ValueError):
            comparison(reference, reference, 2)

    def test_retrieval_requires_all_queries_gold_and_allowed_sources(self):
        fixture = {
            "profile": "primary",
            "entries": [
                {"id": "a", "profile": "primary", "status": "accepted", "person": "friend"},
                {"id": "b", "profile": "other", "status": "accepted", "person": "friend"},
            ],
            "forbidden": ["b"],
            "queries": [{"person": "friend", "expected": ["a"]}],
        }
        row = {"index": 0, "expected": ["a"], "returned": ["a"], "invalid": False, "error": None}
        report = {"results": [row], "failures": 0, "recall_at_8": 1}
        self.assertTrue(retrieval_gate(report, fixture))
        for bad in [
            {**report, "results": []},
            {**report, "results": [row, row]},
            {**report, "results": [{**row, "returned": ["b"]}]},
            {**report, "results": [{**row, "returned": ["a", "a"]}]},
            {**report, "results": [{**row, "error": "timeout"}]},
            {**report, "recall_at_8": 0.90},
        ]:
            with self.subTest(report=bad):
                self.assertFalse(retrieval_gate(bad, fixture))
