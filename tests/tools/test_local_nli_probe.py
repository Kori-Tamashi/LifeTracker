"""The NLI probe keeps neutral scores and full authoritative context."""

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from probe_local_nli import is_supported, premise


class LocalNliProbeTests(unittest.TestCase):
    def test_neutral_is_not_discarded_or_renormalized(self):
        self.assertFalse(is_supported({"entailment": 0.4, "neutral": 0.59, "contradiction": 0.01}))
        self.assertFalse(is_supported({"entailment": 0.899, "neutral": 0.1, "contradiction": 0.001}))
        self.assertTrue(is_supported({"entailment": 0.9, "neutral": 0.1, "contradiction": 0.0}))

    def test_invalid_probabilities_never_approve(self):
        for scores in [
            {"entailment": 1.0},
            {"entailment": float("nan"), "neutral": 0.0, "contradiction": 0.0},
            {"entailment": 1.1, "neutral": 0.0, "contradiction": -0.1},
        ]:
            with self.subTest(scores=scores), self.assertRaises(ValueError):
                is_supported(scores)

    def test_premise_preserves_quotes_subjects_and_separate_episodes(self):
        sources = [
            {
                "source_id": "m1",
                "episode_id": "e1",
                "subject": "OtherPerson",
                "quote": "Анна сказала, что не гуляла.",
            },
            {"source_id": "m2", "episode_id": "e2", "subject": "Owner", "quote": "Я только хотел погулять."},
        ]
        text = premise(sources)
        for value in [
            "e1",
            "e2",
            "другой человек",
            "Анна сказала, что не гуляла.",
            "Я только хотел погулять.",
        ]:
            self.assertIn(value, text)
        with self.assertRaises(ValueError):
            premise(sources + sources[:1])
