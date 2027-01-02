"""Independent JSON Schema validation keeps exact sources while both verdicts remain possible."""

import copy
import json
import sys
import unittest
from pathlib import Path

from jsonschema import Draft202012Validator, ValidationError

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from canonical_source_contract import canonical_evidence_response_format, canonical_sources, source_provenance
from evidence_judgment import parse_evidence


class CanonicalSourceContractTests(unittest.TestCase):
    def setUp(self):
        self.sources = [
            {
                "source_id": "m1",
                "quote": "Дима сказал: «Я читал 📚». Не проверял.",
                "subject": "OtherPerson",
                "message_speaker": "Owner",
            }
        ]
        self.claim = "Проверяемое утверждение."

    def body(self, supported):
        return {
            "evidence": canonical_sources(self.sources),
            "unsupported_parts": [] if supported else [self.claim],
            "question_gap": "none",
            "supported": supported,
        }

    def validator(self, criterion="entailment"):
        schema = canonical_evidence_response_format(self.sources, criterion)["json_schema"]["schema"]
        Draft202012Validator.check_schema(schema)
        return Draft202012Validator(schema)

    def test_both_verdicts_remain_free_with_unchanged_parser(self):
        for supported in [True, False]:
            body = self.body(supported)
            self.validator().validate(body)
            raw = json.dumps(body, ensure_ascii=False)
            self.assertEqual(supported, parse_evidence(raw, self.claim, self.sources)["supported"])

    def test_metadata_cannot_be_appended_to_quote(self):
        body = self.body(True)
        body["evidence"][0]["quote"] += " Owner e1"
        with self.assertRaises(ValidationError):
            self.validator().validate(body)
        with self.assertRaises(ValueError):
            parse_evidence(json.dumps(body), self.claim, self.sources)

    def test_missing_extra_wrong_and_reordered_sources_fail(self):
        second = {"source_id": "m2", "quote": "Другая синтетическая запись."}
        self.sources.append(second)
        expected = canonical_sources(self.sources)
        for changed in [
            expected[:1],
            expected + expected[:1],
            list(reversed(expected)),
            [{"source_id": "foreign", "quote": expected[0]["quote"]}, expected[1]],
        ]:
            body = {**self.body(True), "evidence": changed}
            with self.subTest(changed=changed), self.assertRaises(ValidationError):
                self.validator().validate(body)

    def test_entailment_gap_fixed_but_adequacy_gap_not_hidden(self):
        body = {**self.body(False), "question_gap": "wrong_target"}
        with self.assertRaises(ValidationError):
            self.validator().validate(body)
        self.validator("answer").validate(body)
        self.assertFalse(parse_evidence(json.dumps(body), self.claim, self.sources, "answer")["supported"])

    def test_subject_does_not_become_message_speaker(self):
        source = {"source_id": "m1", "quote": "Синтетика.", "subject": "Owner"}
        self.assertEqual("Unknown", source_provenance([source])[0]["message_speaker"])
        context = source_provenance(self.sources)[0]
        self.assertEqual(("OtherPerson", "Owner"), (context["claim_subject"], context["message_speaker"]))
        with self.assertRaises(ValueError):
            source_provenance([{**source, "message_speaker": "OtherPerson"}])

    def test_invalid_role_values_are_not_hidden_as_unknown(self):
        for key in ["subject", "message_speaker"]:
            for value in ["", False, 0, "invented"]:
                with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                    source_provenance([{**self.sources[0], key: value}])

    def test_excerpt_never_becomes_full_message_without_text(self):
        self.assertEqual("unknown", source_provenance(self.sources)[0]["quote_scope"])
        quote = self.sources[0]["quote"]
        self.assertEqual(
            "full_message",
            source_provenance([{**self.sources[0], "full_message_text": quote}])[0]["quote_scope"],
        )
        full = "Контекст. " + quote + " " + "x" * 500 + " Не подтверждено."
        context = source_provenance([{**self.sources[0], "full_message_text": full}])[0]
        self.assertEqual("excerpt", context["quote_scope"])
        self.assertEqual(full, context["full_message_text"])
        with self.assertRaises(ValueError):
            source_provenance([{**self.sources[0], "full_message_text": "Другая запись."}])

    def test_builder_does_not_mutate_sources_or_consume_gold(self):
        self.sources[0]["expected"] = True
        original = copy.deepcopy(self.sources)
        schema = canonical_evidence_response_format(self.sources)
        self.assertEqual(original, self.sources)
        self.assertNotIn("expected", json.dumps(schema))
        self.sources[0]["quote"] = "Изменено позже."
        self.assertNotEqual(
            self.sources[0]["quote"],
            schema["json_schema"]["schema"]["properties"]["evidence"]["const"][0]["quote"],
        )

    def test_empty_duplicate_or_malformed_sources_fail(self):
        for sources in [[], self.sources * 2, [{"source_id": "m1", "quote": ""}], [None]]:
            with self.subTest(sources=sources), self.assertRaises(ValueError):
                canonical_evidence_response_format(sources)
        with self.assertRaises(ValueError):
            canonical_evidence_response_format(self.sources, "unknown")
