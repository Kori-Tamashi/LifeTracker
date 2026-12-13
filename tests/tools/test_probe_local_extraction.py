import collections
import hashlib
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


class ExtractionProbeTests(unittest.TestCase):
    def test_only_literal_loopback_without_credentials_or_redirect_target(self):
        for value in (
            "https://127.0.0.1:8080",
            "http://example.com:8080",
            "http://localhost:8080",
            "http://127.0.0.1:8080/path",
            "http://user@127.0.0.1:8080",
            "http://127.0.0.1:8080?x=1",
        ):
            with self.subTest(value=value), self.assertRaises(ValueError):
                probe.endpoint(value)
        self.assertEqual("http://[::1]:8080/v1/chat/completions", probe.endpoint("http://[::1]:8080"))

    def test_fabricated_quote_is_rejected(self):
        claim = {"action": "walk", "subject": "owner", "polarity": "affirmed", "quote": "я погулял"}
        with self.assertRaises(ValueError):
            probe.validate_claims({"claims": [claim]}, "Я не выходил из дома.")

    def test_duplicates_are_false_positives(self):
        key = ("walk", "owner", "affirmed")
        self.assertEqual((1, 1, 0), probe.score(collections.Counter([key]), collections.Counter([key, key])))

    def test_other_person_and_negation_do_not_match_owner_fact(self):
        expected = collections.Counter([("exercise", "owner", "negated")])
        actual = collections.Counter([("exercise", "other", "affirmed")])
        self.assertEqual((0, 1, 1), probe.score(expected, actual))

    def test_unexpected_fields_are_rejected(self):
        with self.assertRaises(ValueError):
            probe.validate_claims({"claims": [], "diagnosis": "anything"}, "text")

    def test_corpus_has_unique_ids_and_known_expected_labels(self):
        root = Path(__file__).resolve().parents[1] / "fixtures/ai"
        for name, count in (("action-probe.json", 16), ("action-probe-holdout.json", 24)):
            corpus = json.loads((root / name).read_text())
            self.assertEqual(count, len(corpus))
            self.assertEqual(count, len({case["id"] for case in corpus}))
            for case in corpus:
                for action, subject, polarity in case["expected"]:
                    self.assertIn(action, probe.ACTIONS)
                    self.assertIn(subject, probe.SUBJECTS)
                    self.assertIn(polarity, probe.POLARITIES)

    def test_baseline_prompt_is_preserved_for_comparison(self):
        self.assertEqual(
            "9c8aa9da040d080725309d7cdaf79cdb978647b87ad8b65a082c6e3e9d6fc9bc",
            hashlib.sha256(probe.PROMPTS["v1"].encode()).hexdigest(),
        )

    def test_two_distinct_episodes_are_not_removed_by_tuple_deduplication(self):
        key = ("walk", "owner", "affirmed")
        self.assertEqual((1, 0, 1), probe.score(collections.Counter([key, key]), collections.Counter([key])))

    def test_valid_json_does_not_imply_quality_or_qualification(self):
        envelope = {"choices": [{"finish_reason": "stop", "message": {"content": '{"claims":[]}'}}]}
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(envelope).encode()),
        ):
            report = probe.run(
                "http://127.0.0.1:8080/v1/chat/completions",
                [{"id": "missing", "text": "Я гулял.", "expected": [["walk", "owner", "affirmed"]]}],
                1,
            )
        self.assertEqual(1, report["valid"])
        self.assertEqual(0, report["recall"])
        self.assertIsNone(report["precision"])
        self.assertFalse(report["qualified"])

    def test_truncated_generation_counts_as_missing(self):
        envelope = {"choices": [{"finish_reason": "length", "message": {"content": '{"claims":[]}'}}]}
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(envelope).encode()),
        ):
            report = probe.run(
                "http://127.0.0.1:8080/v1/chat/completions",
                [{"id": "truncated", "text": "Я гулял.", "expected": [["walk", "owner", "affirmed"]]}],
                1,
            )
        self.assertEqual(0, report["valid"])
        self.assertEqual((0, 0, 1), report["cases"][0]["counts"])

    def test_modality_error_is_both_false_positive_and_false_negative(self):
        claim = {
            "action": "walk",
            "subject": "owner",
            "polarity": "affirmed",
            "modality": "reported_occurrence",
            "quote": "Хочу гулять",
        }
        actual = probe.validate_claims({"claims": [claim]}, "Хочу гулять", "v3")
        expected = collections.Counter([("walk", "owner", "affirmed", "intention")])
        self.assertEqual((0, 1, 1), probe.score(expected, actual))

    def test_missing_or_unknown_modality_is_rejected_without_defaulting_to_fact(self):
        claim = {"action": "walk", "subject": "owner", "polarity": "affirmed", "quote": "гулял"}
        for modality in (None, "unknown"):
            candidate = dict(claim)
            if modality:
                candidate["modality"] = modality
            with self.subTest(modality=modality), self.assertRaises(ValueError):
                probe.validate_claims({"claims": [candidate]}, "гулял", "v3")

    def test_legacy_corpus_cannot_silently_score_against_modality_schema(self):
        with patch.object(probe.urllib.request.OpenerDirector, "open") as request:
            with self.assertRaises(ValueError):
                probe.run(
                    "http://127.0.0.1:8080/v1/chat/completions",
                    [{"id": "legacy", "text": "гулял", "expected": [["walk", "owner", "affirmed"]]}],
                    1,
                    "v3",
                )
            request.assert_not_called()

    def test_modality_round_trip_keeps_nonfacts_and_reports_schema_provenance(self):
        for modality in probe.MODALITIES:
            claim = {
                "action": "walk",
                "subject": "owner",
                "polarity": "negated",
                "modality": modality,
                "quote": "не гулял",
            }
            envelope = {
                "choices": [
                    {"finish_reason": "stop", "message": {"content": json.dumps({"claims": [claim]})}}
                ]
            }
            with patch.object(
                probe.urllib.request.OpenerDirector,
                "open",
                return_value=io.BytesIO(json.dumps(envelope).encode()),
            ) as request:
                report = probe.run(
                    "http://127.0.0.1:8080/v1/chat/completions",
                    [
                        {
                            "id": modality,
                            "text": "не гулял",
                            "expected": [["walk", "owner", "negated", modality]],
                        }
                    ],
                    1,
                    "v3",
                )
                body = json.loads(request.call_args.args[0].data)
            self.assertEqual(probe.MODALITY_SCHEMA, body["response_format"]["json_schema"]["schema"])
            self.assertEqual((1, 0, 0), (report["tp"], report["fp"], report["fn"]))
            self.assertEqual("action-probe-v3", report["schema_version"])
            self.assertEqual(
                hashlib.sha256(json.dumps(probe.MODALITY_SCHEMA, sort_keys=True).encode()).hexdigest(),
                report["schema_sha256"],
            )
            self.assertFalse(report["qualified"])

    def test_legacy_schema_hash_is_unchanged(self):
        self.assertEqual(
            "d88b118ff741f2226d0dd7cbd41b898bc5cbb735b30a1f66c89d03afa9da7eef",
            hashlib.sha256(json.dumps(probe.SCHEMA, sort_keys=True).encode()).hexdigest(),
        )


if __name__ == "__main__":
    unittest.main()
