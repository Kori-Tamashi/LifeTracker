import importlib.util
import sys
import unittest
from pathlib import Path

SPEC = importlib.util.spec_from_file_location(
    "grounding", Path(__file__).resolve().parents[2] / "tools/extraction_grounding.py"
)
grounding = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = grounding
SPEC.loader.exec_module(grounding)


def claim(**changes):
    value = {
        "action": "walk",
        "subject": "owner",
        "subject_ref": "owner",
        "episode_ref": "episode-1",
        "polarity": "affirmed",
        "modality": "reported_occurrence",
        "evidence_refs": ["span-1"],
    }
    value.update(changes)
    return value


class ExtractionGroundingTests(unittest.TestCase):
    def setUp(self):
        self.context = grounding.SourceContext.from_utf16(
            "request-one", 2, "Я гулял. Это та же прогулка.", [(0, 8), (9, 18)]
        )

    def output(self, *claims, **changes):
        value = {"request_id": "request-one", "revision": 2, "claims": list(claims)}
        value.update(changes)
        return value

    def test_explicit_retelling_merges_evidence_but_never_rewrites_source(self):
        proposals = grounding.normalize(self.context, self.output(claim(), claim(evidence_refs=["span-2"])))
        self.assertEqual(1, len(proposals))
        self.assertTrue(proposals[0].review_required)
        self.assertEqual(["Я гулял.", "Это та же прогулка"], [s.quote for s in proposals[0].evidence])
        self.assertEqual([0, 9], [s.start for s in proposals[0].evidence])

    def test_distinct_episodes_and_people_are_not_tuple_deduplicated(self):
        for second in (claim(episode_ref="episode-2"), claim(subject="other", subject_ref="person-1")):
            with self.subTest(second=second):
                self.assertEqual(2, len(grounding.normalize(self.context, self.output(claim(), second))))
        others = [claim(subject="other", subject_ref=f"person-{i}") for i in (1, 2)]
        self.assertEqual(2, len(grounding.normalize(self.context, self.output(*others))))

    def test_unknown_identity_or_episode_is_preserved_without_merging_or_owner_promotion(self):
        for uncertain in (
            claim(subject="unknown", subject_ref=None),
            claim(episode_ref=None),
            claim(subject="other", subject_ref=None),
        ):
            with self.subTest(uncertain=uncertain):
                proposals = grounding.normalize(self.context, self.output(uncertain, uncertain))
                self.assertEqual(2, len(proposals))
                self.assertTrue(all(p.identity_unresolved for p in proposals))
                self.assertEqual(uncertain["subject"], proposals[0].subject)

    def test_foreign_request_stale_revision_and_unknown_evidence_are_rejected(self):
        for output in (
            self.output(claim(), request_id="request-two"),
            self.output(claim(), revision=1),
            self.output(claim(), revision=True),
            self.output(claim(evidence_refs=["span-99"])),
            self.output(claim(evidence_refs=["span-1", "span-1"])),
        ):
            with self.subTest(output=output), self.assertRaises(ValueError):
                grounding.normalize(self.context, output)

    def test_model_cannot_supply_a_rewritten_quote_profile_or_global_identity(self):
        for forged in (
            claim(quote="я гулял"),
            claim(profile_id="external"),
            claim(subject="other", subject_ref="global-person"),
            claim(subject="unknown", subject_ref="owner"),
            claim(episode_ref="global-event"),
        ):
            with self.subTest(forged=forged), self.assertRaises(ValueError):
                grounding.normalize(self.context, self.output(forged))

    def test_conflicting_polarity_for_explicit_identity_is_not_silently_overwritten(self):
        with self.assertRaises(ValueError):
            grounding.normalize(self.context, self.output(claim(), claim(polarity="negated")))
        self.assertEqual((), grounding.normalize(self.context, self.output()))

    def test_source_spans_use_utf16_and_reject_split_surrogates(self):
        context = grounding.SourceContext.from_utf16("unicode", 1, "😀 Я гулял.", [(0, 2), (3, 8)])
        self.assertEqual("😀", context.spans[0].quote)
        self.assertEqual("Я гулял.", context.spans[1].quote)
        for boundaries in ([(0, 1)], [(1, 1)], [(0, 99)], [(2, 1)], [(0, 2), (0, 2)]):
            with self.subTest(boundaries=boundaries), self.assertRaises(ValueError):
                grounding.SourceContext.from_utf16("unicode", 1, "😀 Я гулял.", boundaries)


if __name__ == "__main__":
    unittest.main()
