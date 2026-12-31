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

    def test_binary_preflight_accepts_both_kinds_of_non_support_without_approving_them(self):
        from probe_local_nli import smoke_semantics_passed

        rows = [
            {
                "expected_label": "entailment",
                "judgment": True,
                "probabilities": {"entailment": 0.99, "neutral": 0.005, "contradiction": 0.005},
            },
            {
                "expected_label": "neutral",
                "judgment": False,
                "probabilities": {"entailment": 0.001, "neutral": 0.009, "contradiction": 0.99},
            },
        ]
        self.assertTrue(smoke_semantics_passed(rows, "binary"))
        self.assertFalse(smoke_semantics_passed(rows, "three-class"))
        rows[1]["judgment"] = True
        self.assertFalse(smoke_semantics_passed(rows, "binary"))

    def test_corpus_gate_rejects_missing_invalid_or_incorrect_rows(self):
        from probe_local_nli import corpus_gate

        for metrics in [
            {"total": 0, "valid": 0, "correct": 0},
            {"total": 16, "valid": 16, "correct": 16},
            {"total": 17, "valid": 16, "correct": 16},
            {"total": 17, "valid": 17, "correct": 16},
        ]:
            with self.subTest(metrics=metrics):
                self.assertFalse(corpus_gate(metrics, 17))
        self.assertTrue(corpus_gate({"total": 17, "valid": 17, "correct": 17}, 17))

    def test_native_binary_model_keeps_its_complete_probability_distribution(self):
        self.assertTrue(is_supported({"entailment": 0.9, "not_entailment": 0.1}))
        self.assertFalse(is_supported({"entailment": 0.89, "not_entailment": 0.11}))
        # A three-class model may not silently drop neutral and renormalize.
        with self.assertRaises(ValueError):
            is_supported({"entailment": 0.9, "contradiction": 0.1})

    def test_failed_smoke_cannot_become_preflight_success(self):
        from probe_local_nli import smoke_semantics_passed

        for mode in ["binary", "three-class"]:
            self.assertFalse(smoke_semantics_passed([{"judgment": None, "error": "inference failure"}], mode))
