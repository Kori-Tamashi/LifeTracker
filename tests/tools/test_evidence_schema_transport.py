"""Schema transport cannot bypass the unchanged exact-evidence parser or score floor."""

import io
import json
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
from probe_verified_reply import request_judgment


class CapturingOpener:
    def __init__(self, response):
        self.response = response
        self.payload = None

    def open(self, request, timeout):
        self.payload = json.loads(request.data)
        return io.BytesIO(json.dumps(self.response).encode())


class EvidenceSchemaTransportTests(unittest.TestCase):
    def check(self, index):
        report = json.loads(
            (ROOT / "docs/research/results/shared-ministral14b/initial-operability.json").read_text()
        )
        fixture = json.loads((ROOT / "tests/fixtures/ai/shared-llm-operability-v1.json").read_text())
        case = fixture["cases"][index]
        opener = CapturingOpener(report["results"][index]["model_response"])
        result = request_judgment(
            opener,
            "http://127.0.0.1:12345",
            case["claim"],
            case["sources"],
            max_tokens=1024,
            min_true_probability=0.9,
            evidence_first=True,
            evidence_schema=True,
        )
        return opener.payload, result

    def test_native_trace_and_original_score_floor_still_required(self):
        payload, result = self.check(0)
        self.assertTrue(result["supported"])
        self.assertGreaterEqual(result["observed_verdict_probability"], 0.9)
        self.assertFalse(payload["post_sampling_probs"])
        self.assertEqual("json_schema", payload["response_format"]["type"])
        schema = payload["response_format"]["json_schema"]["schema"]
        self.assertEqual(["evidence", "unsupported_parts", "question_gap", "supported"], schema["required"])
        self.assertFalse(schema["additionalProperties"])
        self.assertFalse(schema["properties"]["evidence"]["items"]["additionalProperties"])
        user_input = json.loads(payload["messages"][1]["content"])
        self.assertEqual({"claim", "sources"}, set(user_input))

    def test_model_response_with_extra_source_fields_is_still_rejected(self):
        _, result = self.check(1)
        self.assertIsNone(result["supported"])
        self.assertIn("full authoritative quotes", result["error"])
        self.assertIn("subject", result["raw"])
        self.assertIn("model_response", result)
