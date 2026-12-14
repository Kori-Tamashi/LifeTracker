import copy
import io
import json
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

import jsonschema

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
import probe_grounded_extraction as probe
from extraction_owner_binding import normalize_owner_binding
from grounded_extraction_request import build_request, proposal_schema
from owner_binding_metrics import binding_exact


class OwnerBindingModelTests(unittest.TestCase):
    def setUp(self):
        self.cases = json.loads((ROOT / "tests/fixtures/ai/owner-binding-model-development.json").read_text())

    def prepare(self, id):
        c = next(c for c in self.cases if c["id"] == id)
        context, body = build_request(probe.request_fence(c, "v3"), c["revision"], c["text"], "v3")
        output = {
            "request_id": context.request_id,
            "revision": context.revision,
            "claims": copy.deepcopy(c["claims"]),
        }
        return c, context, body, output

    def test_all_seventeen_goldens_validate_without_annotation_or_category_ids_in_requests(self):
        self.assertEqual(17, len(self.cases))
        for c in self.cases:
            with self.subTest(case=c["id"]):
                _, context, body, output = self.prepare(c["id"])
                jsonschema.validate(output, proposal_schema(context, "v3"))
                batch = normalize_owner_binding(context, output)
                self.assertTrue(all(not a.semantic_verified for a in batch.assertions))
                payload = json.loads(body["messages"][1]["content"])
                self.assertEqual({"request_id", "revision", "sources"}, set(payload))
                self.assertNotEqual(c["id"], payload["request_id"])
                self.assertNotIn(c["id"], body["messages"][0]["content"])
                self.assertNotIn("claims", payload)
                self.assertNotIn("rationale", payload)

    def test_schema_rejects_bare_owner_unresolved_owner_or_invented_verified_flag(self):
        _, context, _, output = self.prepare("ob01-first-person")
        missing = copy.deepcopy(output)
        missing["claims"][0].pop("owner_binding")
        variants = [missing]
        for binding in (
            {"mode": "unresolved", "evidence_refs": []},
            {"mode": "first_person", "evidence_refs": ["span-1"], "semantic_verified": True},
        ):
            value = copy.deepcopy(output)
            value["claims"][0]["owner_binding"] = binding
            variants.append(value)
        for value in variants:
            with self.assertRaises(jsonschema.ValidationError):
                jsonschema.validate(value, proposal_schema(context, "v3"))

    def test_binding_comparison_preserves_retelling_coalescing(self):
        _, context, _, expected = self.prepare("id02-retelling")
        actual = copy.deepcopy(expected)
        actual["claims"] = actual["claims"][:1]
        actual["claims"][0]["evidence_refs"] = ["span-2", "span-3"]
        self.assertTrue(binding_exact(context, expected, actual))
        actual["claims"][0]["owner_binding"]["evidence_refs"] = ["span-3"]
        self.assertFalse(binding_exact(context, expected, actual))

    def test_valid_but_false_owner_binding_is_reported_without_semantic_verification(self):
        c, context, _, output = self.prepare("ob02-named-other")
        output["claims"][0].update(
            subject="owner",
            subject_ref="owner",
            owner_binding={"mode": "first_person", "evidence_refs": ["span-1"]},
        )
        response = {"choices": [{"finish_reason": "stop", "message": {"content": json.dumps(output)}}]}
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(response).encode()),
        ):
            report = probe.run(
                "http://127.0.0.1:8080/v1/chat/completions", [c], contract_version="v3", metric_version="v2"
            )
        self.assertEqual(1, report["valid"])
        self.assertEqual(1, report["unsupported_owner_labels"])
        self.assertEqual(0, report["binding_exact"])
        self.assertFalse(report["cases"][0]["binding_semantics_verified"])
        self.assertFalse(report["qualified"])

    def test_invalid_binding_cannot_hide_behind_zero_owner_errors(self):
        c, _, _, output = self.prepare("ob01-first-person")
        output["claims"][0].pop("owner_binding")
        response = {"choices": [{"finish_reason": "stop", "message": {"content": json.dumps(output)}}]}
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(response).encode()),
        ):
            report = probe.run(
                "http://127.0.0.1:8080/v1/chat/completions", [c], contract_version="v3", metric_version="v2"
            )
        self.assertEqual(0, report["valid"])
        self.assertEqual(1, report["fn"])
        self.assertEqual(1, report["invalid_owner_outputs_unscored"])
        self.assertFalse(report["qualified"])


if __name__ == "__main__":
    unittest.main()
