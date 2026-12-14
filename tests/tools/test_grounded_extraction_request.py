import json
import sys
import unittest
from pathlib import Path

import jsonschema

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
import grounded_extraction_request as request_builder
from extraction_grounding import normalize


class GroundedRequestTests(unittest.TestCase):
    def test_catalogue_preserves_full_text_lines_crlf_and_utf16_without_duplicates(self):
        context, _ = request_builder.build_request("unicode", 2, "😀 Я гулял.\r\n\r\nНе пил.")
        self.assertEqual(
            ["😀 Я гулял.\r\n\r\nНе пил.", "😀 Я гулял.", "Не пил."], [s.quote for s in context.spans]
        )
        self.assertEqual([0, 0, 15], [s.start for s in context.spans])
        self.assertEqual(1, len(request_builder.source_catalogue("one", 1, "Я гулял.").spans))
        with self.assertRaises(ValueError):
            request_builder.source_catalogue("empty", 1, " \n")

    def test_request_contains_only_unlabelled_sources_and_fence(self):
        context, body = request_builder.build_request("case", 2, "Я гулял.")
        payload = json.loads(body["messages"][1]["content"])
        self.assertEqual({"request_id", "revision", "sources"}, set(payload))
        self.assertEqual({"ref", "start", "length", "text"}, set(payload["sources"][0]))
        self.assertEqual("Я гулял.", payload["sources"][0]["text"])
        self.assertEqual({"type": "json_object"}, body["response_format"])
        self.assertEqual(
            ["span-1"],
            request_builder.proposal_schema(context)["properties"]["claims"]["items"]["properties"][
                "evidence_refs"
            ]["items"]["enum"],
        )

    def test_development_annotations_and_semantically_wrong_links(self):
        cases = json.loads((ROOT / "tests/fixtures/ai/identity-development.json").read_text())
        self.assertEqual(12, len(cases))
        self.assertEqual(12, len({c["id"] for c in cases}))
        for case in cases:
            with self.subTest(case=case["id"]):
                context, body = request_builder.build_request(case["id"], case["revision"], case["text"])
                payload = json.loads(body["messages"][1]["content"])
                self.assertNotIn("claims", payload)
                self.assertNotIn("rationale", payload)
                output = {
                    "request_id": case["id"],
                    "revision": case.get("output_revision", case["revision"]),
                    "claims": case["claims"],
                }
                if case["reject"]:
                    with self.assertRaises(ValueError):
                        normalize(context, output)
                    continue
                jsonschema.validate(output, request_builder.proposal_schema(context))
                proposals = normalize(context, output)
                self.assertEqual(case["expected_count"], len(proposals))
                self.assertEqual(case["expected_unresolved"], sum(p.identity_unresolved for p in proposals))
                self.assertTrue(all(p.review_required for p in proposals))
                if "counterexample" in case:
                    output["claims"] = case["counterexample"]
                    jsonschema.validate(output, request_builder.proposal_schema(context))
                    self.assertNotEqual(case["expected_count"], len(normalize(context, output)))


if __name__ == "__main__":
    unittest.main()
