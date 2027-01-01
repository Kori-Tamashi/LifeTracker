"""Native retrieval must retain token boundaries, vector identity and fail closed."""

import subprocess
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
from native_journal_embedding_server import NativeEncoder


def vector():
    return [1.0] + [0.0] * 1023


class NativeEmbeddingBridgeTests(unittest.TestCase):
    def setUp(self):
        self.encoder = NativeEncoder(12345, "synthetic-token")

    def test_runs_without_site_packages(self):
        result = subprocess.run(
            [
                sys.executable,
                "-S",
                "-c",
                "import sys; sys.path.insert(0, 'tools'); import native_journal_embedding_server; "
                "assert not {'torch','transformers','numpy','tokenizers'} & sys.modules.keys()",
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
            timeout=5,
        )
        self.assertEqual(0, result.returncode, result.stderr)

    def test_truncates_at_512_and_preserves_bos_eos(self):
        captured = []

        def post(route, payload):
            captured.append(payload)
            return {"tokens": [0] + list(range(10, 800)) + [2]}

        self.encoder.post = post
        tokens = self.encoder.tokens("синтетика")
        self.assertEqual(512, len(tokens))
        self.assertEqual((0, 2), (tokens[0], tokens[-1]))
        self.assertEqual(519, tokens[-2])
        self.assertTrue(captured[0]["add_special"])
        self.assertTrue(captured[0]["parse_special"])

    def test_invalid_special_tokens_rejected(self):
        for tokens in [[], [0], [1, 10, 2], [0, 10, 1], [0, True, 2]]:
            self.encoder.post = lambda *_, t=tokens: {"tokens": t}
            with self.subTest(tokens=tokens), self.assertRaises(ValueError):
                self.encoder.tokens("text")

    def test_restores_embedding_order_by_unique_index(self):
        self.encoder.tokens = lambda _: [0, 9, 2]
        self.encoder.post = lambda *_: {
            "data": [{"index": 1, "embedding": vector()}, {"index": 0, "embedding": [-v for v in vector()]}]
        }
        self.assertEqual([-1.0, 1.0], [v[0] for v in self.encoder(["one", "two"])])

    def test_missing_duplicate_and_foreign_indices_rejected(self):
        self.encoder.tokens = lambda _: [0, 9, 2]
        for indices in [[], [0], [0, 0], [0, 2], [True, 0]]:
            self.encoder.post = lambda *_, ids=indices: {
                "data": [{"index": i, "embedding": vector()} for i in ids]
            }
            with self.subTest(indices=indices), self.assertRaises(ValueError):
                self.encoder(["one", "two"])

    def test_nonfinite_wrong_width_and_unnormalized_vectors_rejected(self):
        self.encoder.tokens = lambda _: [0, 9, 2]
        for invalid in [[0.0] * 1024, [1.0], [float("nan")] * 1024, [True] + [0.0] * 1023]:
            self.encoder.post = lambda *_, v=invalid: {"data": [{"index": 0, "embedding": v}]}
            with self.subTest(width=len(invalid)), self.assertRaises(ValueError):
                self.encoder(["one"])

    def test_invalid_batch_and_endpoint_rejected(self):
        for texts in [[], [""], ["a"] * 33, ["x" * 20001], [1]]:
            with self.subTest(texts_type=type(texts)), self.assertRaises(ValueError):
                self.encoder(texts)
        for port in [0, -1, 65536, True]:
            with self.subTest(port=port), self.assertRaises(ValueError):
                NativeEncoder(port, "synthetic-token")
