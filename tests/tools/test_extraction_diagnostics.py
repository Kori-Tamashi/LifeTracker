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
CASE = {
    "id": "control",
    "text": "Я гулял.",
    "expected": [["walk", "owner", "affirmed", "reported_occurrence"]],
}


class ExtractionDiagnosticsTests(unittest.TestCase):
    def run_response(self, content, mode="schema", diagnostics=True, finish="stop"):
        envelope = {"choices": [{"finish_reason": finish, "message": {"content": content}}]}
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(envelope).encode()),
        ) as request:
            report = probe.run(
                "http://127.0.0.1:8080/v1/chat/completions", [CASE], 1, "v4", mode, diagnostics
            )
        return report, json.loads(request.call_args.args[0].data)

    def test_matched_controls_differ_only_in_response_format(self):
        schema, a = self.run_response('{"claims":[]}', "schema-text")
        plain, b = self.run_response('{"claims":[]}', "json-text")
        self.assertEqual(schema["prompt_sha256"], plain["prompt_sha256"])
        self.assertNotEqual(a.pop("response_format"), b.pop("response_format"))
        self.assertEqual(a, b)
        self.assertEqual((0, 0, 1), tuple(schema["cases"][0]["counts"]))
        self.assertFalse(plain["qualified"])

    def test_invalid_claims_retain_diagnostic_without_counting_as_valid(self):
        content = json.dumps(
            {
                "claims": [
                    {
                        "action": "walk",
                        "subject": "owner",
                        "polarity": "affirmed",
                        "modality": "intention",
                        "quote": "Нет такой цитаты",
                    }
                ]
            }
        )
        report, _ = self.run_response(content)
        row = report["cases"][0]
        self.assertEqual("claims", row["diagnostic"]["failure_stage"])
        self.assertEqual("Unsupported evidence quote", row["diagnostic"]["validation_error"])
        self.assertEqual(content, row["diagnostic"]["content"])
        self.assertEqual(0, report["valid"])
        self.assertEqual((0, 0, 1), tuple(row["counts"]))

    def test_invalid_json_and_incomplete_generation_are_distinguishable(self):
        for content, finish, stage in [
            ("{", "stop", "result_json"),
            ('{"claims":[]}', "length", "completion"),
        ]:
            with self.subTest(stage=stage):
                report, _ = self.run_response(content, finish=finish)
                self.assertEqual(stage, report["cases"][0]["diagnostic"]["failure_stage"])
                self.assertEqual(0, report["valid"])

    def test_output_is_bounded_and_opt_in(self):
        report, _ = self.run_response("x" * 9000)
        detail = report["cases"][0]["diagnostic"]
        self.assertEqual(8192, len(detail["content"]))
        self.assertTrue(detail["content_truncated"])
        report, _ = self.run_response("{", diagnostics=False)
        self.assertNotIn("diagnostic", report["cases"][0])


if __name__ == "__main__":
    unittest.main()
