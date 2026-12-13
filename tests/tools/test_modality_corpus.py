"""Guard the frozen synthetic modality experiment, not model quality."""

import collections
import hashlib
import importlib.util
import json
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("probe", ROOT / "tools/probe_local_extraction.py")
probe = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(probe)
CORPUS = ROOT / "tests/fixtures/ai/action-modality-holdout.json"


class ModalityCorpusTests(unittest.TestCase):
    def test_frozen_corpus_has_sixty_unique_cases_without_reusing_old_texts(self):
        corpus = json.loads(CORPUS.read_text())
        self.assertEqual(60, len(corpus))
        self.assertEqual(60, len({case["id"] for case in corpus}))
        self.assertEqual(60, len({case["text"] for case in corpus}))
        old_texts = {
            case["text"]
            for name in ("action-probe.json", "action-probe-holdout.json")
            for case in json.loads((CORPUS.parent / name).read_text())
        }
        self.assertFalse(old_texts & {case["text"] for case in corpus})
        self.assertEqual(
            "fcd1871fe05e4fb7bfea4d325e154afff6c44c2054342b3b3296a0bd8db39580",
            hashlib.sha256(CORPUS.read_bytes()).hexdigest(),
        )

    def test_annotation_axes_and_required_semantic_categories_are_present(self):
        corpus = json.loads(CORPUS.read_text())
        modalities = collections.Counter()
        for case in corpus:
            self.assertTrue(case["rationale"].strip())
            self.assertTrue(case["text"].strip())
            for labels in case["expected"]:
                self.assertEqual(4, len(labels))
                for value, choices in zip(
                    labels, (probe.ACTIONS, probe.SUBJECTS, probe.POLARITIES, probe.MODALITIES)
                ):
                    self.assertIn(value, choices)
                modalities[labels[3]] += 1
        self.assertEqual(set(probe.MODALITIES), set(modalities))
        self.assertTrue(all(count >= 10 for count in modalities.values()))
        self.assertTrue(
            {"mixed", "episodes", "retelling", "correction", "injection", "people", "empty"}
            <= {case["category"] for case in corpus}
        )
        self.assertEqual(3, sum(not case["expected"] for case in corpus))


if __name__ == "__main__":
    unittest.main()
