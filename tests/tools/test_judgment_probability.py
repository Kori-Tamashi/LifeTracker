"""Missing, mismatched or low-score verdict evidence cannot approve a claim."""

import math
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from judgment_probability import probability_guard


def reply(parts):
    raw = "".join(text for text, _ in parts)
    rows = [{"token": text, "bytes": list(text.encode()), "logprob": math.log(p)} for text, p in parts]
    return {"choices": [{"logprobs": {"content": rows}}]}, raw


class JudgmentProbabilityTests(unittest.TestCase):
    def test_positive_below_threshold_refuses_and_preserves_raw_decision(self):
        body, raw = reply([('{"supported": ', 1), ("true", 0.89), ("}", 1)])
        result = probability_guard(body, raw, True)
        self.assertFalse(result["judgment"])
        self.assertTrue(result["raw_judgment"])
        self.assertAlmostEqual(0.89, result["observed_verdict_probability"])

    def test_split_verdict_uses_joint_score_without_renormalizing(self):
        body, raw = reply([('{"supported": ', 1), ("tr", 0.97), ("ue", 0.97), ("}", 1)])
        result = probability_guard(body, raw, True)
        self.assertTrue(result["judgment"])
        self.assertAlmostEqual(0.97 * 0.97, result["observed_verdict_probability"])

    def test_missing_post_sampling_or_mismatched_trace_fails(self):
        body, raw = reply([('{"supported": ', 1), ("true", 0.99), ("}", 1)])
        with self.assertRaises(ValueError):
            probability_guard({"choices": [{}]}, raw, True)
        with self.assertRaises(ValueError):
            probability_guard(body, raw + " ", True)
        row = body["choices"][0]["logprobs"]["content"][1]
        row["prob"] = 0.99
        del row["logprob"]
        with self.assertRaises(ValueError):
            probability_guard(body, raw, True)

    def test_negative_is_never_converted_to_positive(self):
        body, raw = reply([('{"supported": ', 1), ("false", 0.99), ("}", 1)])
        self.assertFalse(probability_guard(body, raw, False)["judgment"])

    def test_malformed_metadata_never_leaves_a_positive_decision(self):
        for record in [None, {}, {"content": [None]}, {"content": [{"bytes": [999], "logprob": 0}]}]:
            body = {"choices": [{"logprobs": record}]}
            with self.subTest(record=record), self.assertRaises(ValueError):
                probability_guard(body, '{"supported":true}', True)

    def test_native_api_fenced_trace_aligns_only_exact_json_body(self):
        import json

        source = (
            Path(__file__).resolve().parents[2]
            / "docs/research/results/shared-llm/api-logprobs-diagnostic-v1.json"
        )
        body = json.loads(source.read_text())["response"]
        raw = body["choices"][0]["message"]["content"]
        result = probability_guard(body, raw, True)
        self.assertTrue(result["judgment"])
        self.assertEqual("api_json_fence", result["trace_alignment"])
        self.assertGreaterEqual(result["observed_verdict_probability"], 0.9)

    def test_fence_cannot_hide_extra_prose_or_a_different_verdict(self):
        body, _ = reply([('Explanation\n```json\n{"supported":', 1), ("true", 0.99), ("}\n```", 1)])
        with self.assertRaises(ValueError):
            probability_guard(body, '{"supported":true}', True)
