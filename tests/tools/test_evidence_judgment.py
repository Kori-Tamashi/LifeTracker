"""A citation trace must preserve complete context and cannot contradict its verdict."""

import json
import math
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from evidence_judgment import checked_judgment, parse_evidence
from judgment_probability import probability_guard


class EvidenceJudgmentTests(unittest.TestCase):
    def setUp(self):
        self.claim = "Мария выиграла турнир."
        self.sources = [{"source_id": "s1", "quote": "Мария сказала, что выиграла турнир."}]
        self.value = {
            "evidence": self.sources,
            "unsupported_parts": [self.claim],
            "question_gap": "none",
            "supported": False,
        }

    def test_full_attribution_is_preserved(self):
        self.assertFalse(parse_evidence(json.dumps(self.value), self.claim, self.sources)["supported"])
        self.value["evidence"] = [{"source_id": "s1", "quote": "выиграла турнир."}]
        with self.assertRaises(ValueError):
            parse_evidence(json.dumps(self.value), self.claim, self.sources)

    def test_rejects_wrong_source_extra_missing_or_duplicate_records(self):
        for evidence in [[], self.sources * 2, [{"source_id": "s2", "quote": self.sources[0]["quote"]}]]:
            with self.subTest(evidence=evidence), self.assertRaises(ValueError):
                parse_evidence(json.dumps({**self.value, "evidence": evidence}), self.claim, self.sources)

    def test_rejects_nonliteral_fragments_or_contradictory_verdict(self):
        for parts, supported in [(["несуществующий фрагмент"], False), ([self.claim], True), ([], False)]:
            with self.subTest(parts=parts), self.assertRaises(ValueError):
                parse_evidence(
                    json.dumps({**self.value, "unsupported_parts": parts, "supported": supported}),
                    self.claim,
                    self.sources,
                )

    def test_answer_gap_can_refuse_factual_off_target_answer(self):
        raw = json.dumps({**self.value, "unsupported_parts": [], "question_gap": "wrong_target"})
        self.assertFalse(parse_evidence(raw, self.claim, self.sources, "answer")["supported"])
        with self.assertRaises(ValueError):
            parse_evidence(raw, self.claim, self.sources)

    def test_order_duplicates_and_free_form_rationale_rejected(self):
        for raw in [
            json.dumps(dict(reversed(list(self.value.items())))),
            json.dumps({**self.value, "reasoning": "extra"}),
            json.dumps(self.value)[:-1] + ', "supported": false}',
        ]:
            with self.subTest(raw=raw), self.assertRaises(ValueError):
                parse_evidence(raw, self.claim, self.sources)

    def test_unicode_byte_split_and_literal_fake_verdict_do_not_change_score(self):
        value = {
            "evidence": [{"source_id": "s1", "quote": 'Цитата: "supported": true'}],
            "unsupported_parts": ["неверно"],
            "question_gap": "none",
            "supported": False,
        }
        raw = json.dumps(value, ensure_ascii=False)
        prefix, suffix = raw.rsplit("false", 1)
        # Split a Cyrillic character between native byte tokens.
        encoded = prefix.encode()
        pieces = [
            encoded[:1],
            encoded[1 : encoded.index("Ц".encode()) + 1],
            encoded[encoded.index("Ц".encode()) + 1 :],
            b"false",
            suffix.encode(),
        ]
        rows = [{"bytes": list(p), "logprob": math.log(0.95) if p == b"false" else 0} for p in pieces]
        response = {"choices": [{"finish_reason": "stop", "logprobs": {"content": rows}}]}
        result = probability_guard(response, raw, False)
        self.assertAlmostEqual(0.95, result["observed_verdict_probability"])
        self.assertFalse(result["judgment"])

    def test_truncated_positive_response_and_missing_logprobs_fail_closed(self):
        value = {**self.value, "unsupported_parts": [], "supported": True}
        raw = json.dumps(value)
        with self.assertRaises(ValueError):
            checked_judgment({"choices": [{}]}, raw, self.claim, self.sources)
        response = {
            "choices": [{"finish_reason": "length", "logprobs": {"content": [{"token": raw, "logprob": 0}]}}]
        }
        with self.assertRaises(ValueError):
            checked_judgment(response, raw, self.claim, self.sources)
