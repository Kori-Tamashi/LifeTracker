import hashlib
import importlib.util
import io
import json
import unittest
from pathlib import Path
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location(
    "probe", Path(__file__).resolve().parents[2] / "tools/probe_local_extraction.py"
)
probe = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(probe)


class ModalityV4Tests(unittest.TestCase):
    def test_control_prompt_and_schema_are_preserved(self):
        self.assertEqual(
            "967cc2c87cdac821fda0ba874d31187d958ae8d43c2a0c3ac378aaacfccd994e",
            hashlib.sha256(probe.PROMPTS["v3"].encode()).hexdigest(),
        )
        self.assertEqual(probe.schema_for("v3"), probe.schema_for("v4"))

    def test_v4_uses_four_axis_schema_and_counts_intention_as_a_semantic_error(self):
        claim = {
            "action": "walk",
            "subject": "owner",
            "polarity": "affirmed",
            "modality": "intention",
            "quote": "Я гулял",
        }
        envelope = {
            "choices": [{"finish_reason": "stop", "message": {"content": json.dumps({"claims": [claim]})}}]
        }
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(envelope).encode()),
        ) as request:
            report = probe.run(
                "http://127.0.0.1:8080/v1/chat/completions",
                [
                    {
                        "id": "v4",
                        "text": "Я гулял",
                        "expected": [["walk", "owner", "affirmed", "reported_occurrence"]],
                    }
                ],
                1,
                "v4",
            )
        body = json.loads(request.call_args.args[0].data)
        self.assertEqual(probe.MODALITY_SCHEMA, body["response_format"]["json_schema"]["schema"])
        self.assertEqual(probe.PROMPTS["v4"], body["messages"][0]["content"])
        self.assertEqual((0, 1, 1), (report["tp"], report["fp"], report["fn"]))
        self.assertEqual("action-probe-v3", report["schema_version"])
        self.assertEqual("v4", report["prompt_revision"])
        self.assertFalse(report["qualified"])

    def test_v4_rejects_missing_modality_instead_of_defaulting_to_occurrence(self):
        claim = {"action": "walk", "subject": "owner", "polarity": "affirmed", "quote": "гулял"}
        with self.assertRaises(ValueError):
            probe.validate_claims({"claims": [claim]}, "гулял", "v4")


if __name__ == "__main__":
    unittest.main()
