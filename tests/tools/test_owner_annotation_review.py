import copy
import hashlib
import json
import sys
import unittest
from pathlib import Path

import jsonschema

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
from extraction_owner_binding import normalize_owner_binding, owner_dispositions
from grounded_extraction_metrics_v2 import compare
from grounded_extraction_request import build_request, proposal_schema
from owner_binding_metrics import binding_exact
from probe_grounded_extraction import request_fence
from source_catalogue_control import remap_claims


class OwnerAnnotationReviewTests(unittest.TestCase):
    def setUp(self):
        original = ROOT / "tests/fixtures/ai/owner-binding-model-development.json"
        self.assertEqual(
            "cc6c89e0f58ae53eed569e9aaafe578bb2c37b436c832e1e5dd39bfc0f07a373",
            hashlib.sha256(original.read_bytes()).hexdigest(),
        )
        self.original = json.loads(original.read_text())
        self.reviewed = json.loads(
            (ROOT / "tests/fixtures/ai/owner-binding-model-development-v2.json").read_text()
        )

    def test_only_ob05_episode_and_documented_annotation_metadata_change(self):
        self.assertEqual(17, len(self.reviewed))
        restored = copy.deepcopy(self.reviewed)
        for old, new in zip(self.original, restored):
            self.assertEqual("owner-binding-model-dev-v2", new["annotation_version"])
            new["annotation_version"] = old["annotation_version"]
            if old["id"] == "ob05-unknown-speaker":
                self.assertIsNone(old["claims"][0]["episode_ref"])
                self.assertEqual("episode-1", new["claims"][0]["episode_ref"])
                new["claims"][0]["episode_ref"] = None
                new["rationale"] = old["rationale"]
        self.assertEqual(self.original, restored)

    def test_both_catalogues_validate_without_gold_or_version_leaking_into_requests(self):
        for old, new in zip(self.original, self.reviewed):
            fence = request_fence(new, "v3")
            overlap, _ = build_request(fence, new["revision"], new["text"], "v3")
            for catalogue in ("overlap", "lines"):
                with self.subTest(case=new["id"], catalogue=catalogue):
                    context, body = build_request(fence, new["revision"], new["text"], "v3", catalogue)
                    self.assertEqual(
                        (context, body),
                        build_request(
                            request_fence(old, "v3"), old["revision"], old["text"], "v3", catalogue
                        ),
                    )
                    output = {
                        "request_id": fence,
                        "revision": new["revision"],
                        "claims": (
                            remap_claims(overlap, context, new["claims"])
                            if catalogue == "lines"
                            else copy.deepcopy(new["claims"])
                        ),
                    }
                    jsonschema.validate(output, proposal_schema(context, "v3"))
                    batch = normalize_owner_binding(context, output)
                    self.assertTrue(all(p.review_required for p in batch.proposals))
                    self.assertTrue(all(not a.semantic_verified for a in batch.assertions))
                    self.assertTrue(all(a.review_required for a in batch.assertions))

    def test_episode_alias_does_not_resolve_unknown_person_or_authorize_owner(self):
        c = next(c for c in self.reviewed if c["id"] == "ob05-unknown-speaker")
        context, _ = build_request(request_fence(c, "v3"), c["revision"], c["text"], "v3")
        expected = {"request_id": context.request_id, "revision": c["revision"], "claims": c["claims"]}
        proposals = normalize_owner_binding(context, expected).proposals
        self.assertTrue(proposals[0].identity_unresolved)
        for mutation in ("unresolved_episode", "invented_owner"):
            actual = copy.deepcopy(expected)
            claim = actual["claims"][0]
            if mutation == "unresolved_episode":
                claim["episode_ref"] = None
            else:
                claim.update(subject="owner", subject_ref="owner")
                claim["owner_binding"] = {"mode": "first_person", "evidence_refs": ["span-1"]}
            mutated = normalize_owner_binding(context, actual).proposals
            self.assertFalse(compare(proposals, mutated)["relations_exact"])
            self.assertFalse(compare(proposals, mutated)["anchored_exact"])
            self.assertFalse(binding_exact(context, expected, actual))
            self.assertEqual(
                int(mutation == "invented_owner"),
                owner_dispositions(proposals, mutated)["unsupported_owner_labels"],
            )
        for id in ("id06-unknown-episode", "ob08-unknown-episode"):
            c = next(c for c in self.reviewed if c["id"] == id)
            self.assertIsNone(c["claims"][0]["episode_ref"])


if __name__ == "__main__":
    unittest.main()
