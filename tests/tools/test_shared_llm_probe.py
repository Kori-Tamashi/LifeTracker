"""One-model qualification must not accept incomplete or self-reported passing cases."""

import math
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from probe_shared_llm import case_rows, labeled_gate


class SharedLlmGateTests(unittest.TestCase):
    def test_missing_duplicate_or_foreign_cases_fail(self):
        fixture = {"cases": [{"id": "a"}, {"id": "b"}]}
        for rows in [[{"id": "a"}], [{"id": "a"}, {"id": "a"}], [{"id": "a"}, {"id": "c"}]]:
            with self.subTest(rows=rows), self.assertRaises(ValueError):
                case_rows({"results": rows}, fixture)

    def test_rechecks_model_evidence_against_frozen_gold(self):
        raw = '{"supported":true}'
        trace = {
            "content": [
                {"token": '{"supported":', "logprob": 0},
                {"token": "true", "logprob": math.log(0.95)},
                {"token": "}", "logprob": 0},
            ]
        }
        report = {
            "results": [{"id": "a", "raw": raw, "judgment": True, "native_logprobs": trace, "error": None}]
        }
        self.assertTrue(labeled_gate(report, {"cases": [{"id": "a", "expected": True}]}))
        self.assertFalse(labeled_gate(report, {"cases": [{"id": "a", "expected": False}]}))
        trace["content"][1]["logprob"] = math.log(0.8)
        self.assertFalse(labeled_gate(report, {"cases": [{"id": "a", "expected": True}]}))
