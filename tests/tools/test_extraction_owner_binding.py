import copy
import json
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
from extraction_owner_binding import normalize_owner_binding, owner_dispositions
from grounded_extraction_request import source_catalogue


class OwnerBindingTests(unittest.TestCase):
    def setUp(self):
        self.cases = json.loads((ROOT / "tests/fixtures/ai/owner-binding-development.json").read_text())

    def prepare(self, id):
        case = next(c for c in self.cases if c["id"] == id)
        context = source_catalogue(case["id"], case["revision"], case["text"])
        output = {
            "request_id": case["id"],
            "revision": case["revision"],
            "claims": copy.deepcopy(case["claims"]),
        }
        return context, output

    def test_all_contrasts_preserve_review_and_never_verify_binding_semantics(self):
        self.assertEqual(8, len(self.cases))
        for case in self.cases:
            with self.subTest(case=case["id"]):
                context, output = self.prepare(case["id"])
                batch = normalize_owner_binding(context, output)
                self.assertEqual(context, batch.context)
                self.assertTrue(all(p.review_required for p in batch.proposals))
                self.assertTrue(all(a.review_required and not a.semantic_verified for a in batch.assertions))
                self.assertEqual(case["claims"][0]["subject"], batch.proposals[0].subject)

    def test_bare_owner_unresolved_owner_or_foreign_proof_refs_are_rejected(self):
        context, output = self.prepare("ob01-first-person")
        variants = []
        missing = copy.deepcopy(output)
        missing["claims"][0].pop("owner_binding")
        variants.append(missing)
        for binding in (
            {"mode": "unresolved", "evidence_refs": []},
            {"mode": "first_person", "evidence_refs": ["span-999"]},
            {"mode": "first_person", "evidence_refs": ["span-1", "span-1"]},
            {"mode": "first_person", "evidence_refs": ["span-1"], "semantic_verified": True},
        ):
            value = copy.deepcopy(output)
            value["claims"][0]["owner_binding"] = binding
            variants.append(value)
        for variant in variants:
            with self.subTest(variant=variant), self.assertRaises(ValueError):
                normalize_owner_binding(context, variant)

    def test_structurally_valid_named_or_quoted_owner_proof_is_still_unverified(self):
        for id in ("ob02-named-other", "ob04-quoted-neighbour", "ob07-same-name-other"):
            with self.subTest(id=id):
                context, output = self.prepare(id)
                expected = normalize_owner_binding(context, output)
                forged = copy.deepcopy(output)
                forged["claims"][0].update(
                    subject="owner",
                    subject_ref="owner",
                    owner_binding={"mode": "first_person", "evidence_refs": ["span-1"]},
                )
                actual = normalize_owner_binding(context, forged)
                self.assertFalse(actual.assertions[0].semantic_verified)
                self.assertTrue(actual.proposals[0].review_required)
                self.assertEqual(
                    1, owner_dispositions(expected.proposals, actual.proposals)["unsupported_owner_labels"]
                )

    def test_unknown_episode_is_not_counted_as_unsupported_owner(self):
        context, output = self.prepare("ob01-first-person")
        expected = normalize_owner_binding(context, output)
        output["claims"][0]["episode_ref"] = None
        actual = normalize_owner_binding(context, output)
        counters = owner_dispositions(expected.proposals, actual.proposals)
        self.assertEqual(0, counters["unsupported_owner_labels"])
        self.assertEqual(1, counters["conservative_unknown_label_matches"])
        self.assertEqual(1, counters["unresolved_episodes"])

    def test_raw_claim_proofs_and_fence_survive_retelling_normalization(self):
        context, output = self.prepare("ob01-first-person")
        output["claims"].append(copy.deepcopy(output["claims"][0]))
        batch = normalize_owner_binding(context, output)
        self.assertEqual(1, len(batch.proposals))
        self.assertEqual([0, 1], [a.claim_index for a in batch.assertions])
        self.assertEqual(context.request_id, batch.context.request_id)
        output["revision"] = 0
        with self.assertRaises(ValueError):
            normalize_owner_binding(context, output)


if __name__ == "__main__":
    unittest.main()
