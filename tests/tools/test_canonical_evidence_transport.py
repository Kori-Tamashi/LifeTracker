"""Opt-in canonical schemas preserve payload semantics, both verdicts and the score floor."""

import io
import json
import math
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from probe_verified_reply import request_judgment


class FakeTransport:
    def __init__(self, decision, source, claim):
        value = {
            "evidence": [source],
            "unsupported_parts": [] if decision else [claim],
            "question_gap": "none",
            "supported": decision,
        }
        raw = json.dumps(value, ensure_ascii=False)
        word = "true" if decision else "false"
        start = raw.rindex(word)
        parts = [raw[:start], word, raw[start + len(word) :]]
        rows = [
            {"bytes": list(text.encode()), "logprob": math.log(0.99) if i == 1 else 0}
            for i, text in enumerate(parts)
        ]
        self.body = {
            "choices": [{"message": {"content": raw}, "finish_reason": "stop", "logprobs": {"content": rows}}]
        }
        self.payload = None

    def open(self, request, timeout):
        self.payload = json.loads(request.data)
        return io.BytesIO(json.dumps(self.body).encode())


class CanonicalEvidenceTransportTests(unittest.TestCase):
    def test_both_decisions_use_case_specific_quotes_without_gold_or_role_inference(self):
        source = {"source_id": "m1", "quote": "Синий синтетический стул."}
        for expected in [True, False]:
            claim = "Стул синтетический." if expected else "Стул красный."
            opener = FakeTransport(expected, source, claim)
            result = request_judgment(
                opener,
                "http://127.0.0.1:12345",
                claim,
                [source],
                max_tokens=1024,
                min_true_probability=0.9,
                evidence_first=True,
                evidence_schema=True,
                canonical_evidence=True,
            )
            self.assertEqual(expected, result["supported"])
            self.assertGreaterEqual(result["observed_verdict_probability"], 0.9)
            schema = opener.payload["response_format"]["json_schema"]["schema"]
            self.assertEqual([source], schema["properties"]["evidence"]["const"])
            self.assertEqual({"const": "none"}, schema["properties"]["question_gap"])
            self.assertEqual({"type": "boolean"}, schema["properties"]["supported"])
            user = json.loads(opener.payload["messages"][1]["content"])
            self.assertEqual({"claim": claim, "sources": [source]}, user)
            self.assertFalse(opener.payload["post_sampling_probs"])
            self.assertEqual(64, len(result["response_format_sha256"]))

    def test_missing_strict_flags_fail_before_transport(self):
        for kwargs in [
            {},
            {"evidence_first": True},
            {"evidence_first": True, "evidence_schema": True, "min_true_probability": 0.89},
        ]:
            with self.subTest(kwargs=kwargs), self.assertRaises(ValueError):
                request_judgment(
                    None, "http://127.0.0.1:12345", "claim", [], canonical_evidence=True, **kwargs
                )
