"""Opt-in assistant wording preserves the frozen default and citation requirements."""

import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
from probe_grounded_reply import ASSISTANT_VOICE, INSTRUCTION, generation_instruction


class GroundedReplyVoiceTests(unittest.TestCase):
    def test_historical_default_is_unchanged(self):
        self.assertEqual(INSTRUCTION, generation_instruction())
        self.assertNotIn(ASSISTANT_VOICE, generation_instruction())

    def test_opt_in_retains_factual_and_citation_contract_before_wording(self):
        prompt = generation_instruction(True)
        self.assertEqual(INSTRUCTION + "\n" + ASSISTANT_VOICE, prompt)
        self.assertIn("цитаты остаются дословными", prompt)
        self.assertIn("на «вы»", prompt)
