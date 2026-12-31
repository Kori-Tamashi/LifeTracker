"""Unchecked claims and arbitrary clarifications must never become displayed answers."""

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from probe_verified_reply import REFUSAL, check_reply


class VerifiedReplyTests(unittest.TestCase):
    def setUp(self):
        self.source = {
            "source_id": "m1",
            "quote": "Анна сказала, что гуляла.",
            "subject": "OtherPerson",
            "episode_id": "e1",
        }
        self.claim = {
            "text": "Анна сказала, что гуляла.",
            "citations": [{"source_id": "m1", "quote": "гуляла"}],
        }

    def validate(self, raw, sources):
        return {"claims": [self.claim], "clarification": "Почему владелец гулял?"}

    def test_uses_full_authoritative_context_and_never_displays_clarification(self):
        def judge(claim, sources):
            self.assertEqual([self.source], sources)
            return {"supported": True}

        result = check_reply("unused", [self.source], self.validate, judge)
        self.assertEqual(self.claim["text"], result["display_text"])
        self.assertEqual("accepted_by_experimental_verifier", result["status"])

    def test_one_rejected_claim_refuses_whole_answer(self):
        def validate(raw, sources):
            return {"claims": [self.claim, {**self.claim, "text": "Владелец гулял."}]}

        result = check_reply(
            "unused",
            [self.source],
            validate,
            lambda claim, sources: {"supported": claim == self.claim["text"]},
        )
        self.assertEqual(REFUSAL, result["display_text"])
        self.assertEqual("refused", result["status"])
        self.assertEqual(2, len(result["checks"]))

    def test_errors_in_citations_or_verifier_refuse_without_leaking_text(self):
        def fail(*args):
            raise ValueError("Malformed response.")

        for validate, judge in [(fail, fail), (self.validate, fail)]:
            with self.subTest(validate=validate):
                result = check_reply("unused", [self.source], validate, judge)
                self.assertEqual(REFUSAL, result["display_text"])
                self.assertIsNotNone(result["error"])

    def test_no_claims_cannot_display_unchecked_clarification(self):
        result = check_reply("unused", [self.source], lambda *args: {"claims": []}, lambda *args: self.fail())
        self.assertEqual(REFUSAL, result["display_text"])

    def test_duplicate_sources_fail_before_validation(self):
        result = check_reply(
            "unused", [self.source, self.source], lambda *args: self.fail(), lambda *args: self.fail()
        )
        self.assertEqual(REFUSAL, result["display_text"])
        self.assertIn("Duplicate", result["error"])

    def test_true_claims_cannot_bypass_rejected_or_failed_answer_check(self):
        for outcome in [False, None]:
            with self.subTest(outcome=outcome):
                result = check_reply(
                    "unused",
                    [self.source],
                    self.validate,
                    lambda *args: {"supported": True},
                    lambda *args: {"supported": outcome},
                )
                self.assertEqual(REFUSAL, result["display_text"])
                self.assertEqual("refused", result["status"])
                self.assertIn("answer_check", result)

    def test_answer_check_runs_only_after_all_claims_pass(self):
        result = check_reply(
            "unused",
            [self.source],
            self.validate,
            lambda *args: {"supported": False},
            lambda *args: self.fail("Rejected claims must not reach answer approval."),
        )
        self.assertEqual(REFUSAL, result["display_text"])

    def test_both_checks_required_for_answer_acceptance(self):
        result = check_reply(
            "unused",
            [self.source],
            self.validate,
            lambda *args: {"supported": True},
            lambda *args: {"supported": True},
        )
        self.assertEqual(self.claim["text"], result["display_text"])

    def test_invalid_verifier_evidence_is_refused_and_exposed_as_error(self):
        result = check_reply(
            "unused",
            [self.source],
            self.validate,
            lambda *args: {"supported": None, "raw": '{"supported":true}', "error": "missing score"},
        )
        self.assertEqual(REFUSAL, result["display_text"])
        self.assertEqual("missing score", result["error"])
        self.assertEqual('{"supported":true}', result["checks"][0]["raw"])
