"""Owner journeys through a real process and public HTTP only; synthetic profiles."""

import json
import os
import sys
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "tools"))
from smoke_local_api import OPENER, start, stop
from smoke_profile_backup import maintenance


class OwnerJourney(unittest.TestCase):
    def setUp(self):
        self.host = Path(os.environ["LIFETRACKER_E2E_HOST"]).resolve(strict=True)
        self.temporary = tempfile.TemporaryDirectory(prefix="lifetracker-e2e-synthetic-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.process = None
        self.addCleanup(self.close)
        self.open()

    def open(self):
        self.process, self.url = start(self.host, self.root)
        self.token = (self.root / "owner.credential").read_text()

    def close(self):
        if self.process:
            process, self.process = self.process, None
            stop(process)

    def request(self, path, body=None, method=None, command=None, status=200):
        headers = {"Authorization": "Bearer " + self.token}
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            identity = command or str(uuid4())
            headers.update(
                {"Content-Type": "application/json", "Idempotency-Key": identity, "X-Command-ID": identity}
            )
        request = Request(self.url + "/api/v1/" + path, data=data, headers=headers, method=method)
        try:
            response = OPENER.open(request, timeout=10)
        except HTTPError as error:
            response = error
        with response:
            self.assertEqual(status, response.status)
            return json.load(response)

    def test_state_record_correct_restart_replay(self):
        now = datetime.now(timezone.utc).isoformat()
        command = str(uuid4())
        body = {
            "observed_at": now,
            "values": [
                {"metric": metric, "score": score}
                for metric, score in [("energy", 7), ("mood", 8), ("anxiety", 2), ("physical_wellbeing", 7.5)]
            ],
        }
        receipt = self.request("assessments", body, command=command)
        current = self.request("state/current")
        self.assertEqual(7, current["balance"])
        history = self.request("assessments")["items"]
        energy = next(item for item in history if item["metric"] == "energy")
        correction = {
            "expected_revision": 1,
            "observed_at": now,
            "score": 8,
            "reason": "Synthetic corrected entry",
        }
        revised = self.request("assessments/" + energy["id"], correction, "PATCH")
        self.assertEqual(2, revised["revision"])
        self.assertEqual(7.5, self.request("state/current")["balance"])
        self.request("assessments/" + energy["id"], correction, "PATCH", status=409)
        token = self.token
        self.close()
        self.open()
        self.assertEqual(token, self.token)
        self.assertEqual(receipt, self.request("assessments", body, command=command))
        history = self.request("assessments")["items"]
        self.assertEqual(4, len(history))
        self.assertEqual(2, next(item for item in history if item["id"] == energy["id"])["revision"])

    def test_journal_create_correct_history_restart_replay(self):
        identity, correction_id = str(uuid4()), str(uuid4())
        body = {"text": "Synthetic owner note 🌿\nA second line."}
        receipt = self.request("messages", body, command=identity)
        identifier = receipt["resource_id"]
        saved = self.request("messages/" + identifier)
        self.assertEqual(body["text"], saved["text"])
        correction = {"expected_revision": 1, "text": "Synthetic corrected note."}
        patched = self.request("messages/" + identifier, correction, "PATCH", command=correction_id)
        self.assertEqual(2, patched["revision"])
        self.request("messages/" + identifier, correction, "PATCH", status=409)
        versions = self.request("messages/" + identifier + "/history")["items"]
        self.assertEqual([2, 1], [item["revision"] for item in versions])
        self.assertEqual([correction["text"], body["text"]], [item["text"] for item in versions])
        self.close()
        self.open()
        self.assertEqual(receipt, self.request("messages", body, command=identity))
        self.assertEqual(
            patched, self.request("messages/" + identifier, correction, "PATCH", command=correction_id)
        )
        feed = self.request("messages")["items"]
        self.assertEqual(1, len(feed))
        self.assertEqual(correction["text"], feed[0]["text"])
        self.assertEqual(2, self.request("messages/" + identifier)["revision"])

    def test_behavior_evidence_recurrence_correction_restart_and_reconfirmation(self):
        today = datetime.now(timezone(timedelta(hours=3))).date()
        pattern_id = None
        source_ids = []
        for index, day in enumerate([today, today - timedelta(days=1), today - timedelta(days=1)]):
            text = f"Синтетическая прогулка номер {index}."
            message = self.request("messages", {"text": text})["resource_id"]
            source_ids.append(message)
            body = {
                "message_id": message,
                "expected_message_revision": 1,
                "description": "Прогулка",
                "quote": text,
                "occurred_on": day.isoformat(),
                "occurred": True,
                "contradicts": False,
            }
            if pattern_id is None:
                body["title"] = "Синтетические прогулки"
            else:
                body.update(pattern_id=pattern_id, expected_pattern_revision=index)
            receipt = self.request("behavior-patterns/evidence", body)
            pattern_id = receipt["resource_id"]
        pattern = self.request("behavior-patterns/" + pattern_id)
        self.assertEqual("supported", pattern["assessment"]["status"])
        self.assertEqual(3, pattern["assessment"]["independent_episodes"])
        first = next(item for item in pattern["evidence"] if item["message_id"] == source_ids[0])
        corrected = "Синтетическая прогулка после уточнения."
        self.request("messages/" + source_ids[0], {"expected_revision": 1, "text": corrected}, "PATCH")
        self.close()
        self.open()
        stale = self.request("behavior-patterns/" + pattern_id)
        self.assertEqual("insufficient_evidence", stale["assessment"]["status"])
        stale_fact = next(item for item in stale["evidence"] if item["message_id"] == source_ids[0])
        self.assertTrue(stale_fact["is_stale"])
        self.assertEqual("ineligible_claim", stale_fact["exclusion_reason"])
        command = str(uuid4())
        confirmation = {
            "pattern_id": pattern_id,
            "expected_pattern_revision": 3,
            "message_id": source_ids[0],
            "expected_message_revision": 2,
            "extraction_id": first["extraction_id"],
            "episode_id": first["episode_id"],
            "description": "Уточнённая прогулка",
            "quote": corrected,
            "occurred_on": first["occurred_on"],
            "occurred": True,
            "contradicts": False,
        }
        receipt = self.request("behavior-patterns/evidence", confirmation, command=command)
        self.assertEqual(4, receipt["revision"])
        self.close()
        self.open()
        self.assertEqual(receipt, self.request("behavior-patterns/evidence", confirmation, command=command))
        restored = self.request("behavior-patterns/" + pattern_id)
        self.assertEqual("supported", restored["assessment"]["status"])
        self.assertEqual(3, len(restored["evidence"]))
        self.assertFalse(any(item["is_stale"] for item in restored["evidence"]))

        # A restored profile must retain the new module and its command receipts, not only State rows.
        self.close()
        original_root = self.root
        with tempfile.TemporaryDirectory(prefix="lifetracker-behavior-backup-synthetic-") as temporary:
            backup = Path(temporary) / "backup"
            restored_root = Path(temporary) / "restored"
            maintenance(self.host, original_root, "backup", backup)
            maintenance(self.host, original_root, "verify-backup", backup)
            maintenance(self.host, original_root, "restore", backup, restored_root)
            try:
                self.root = restored_root
                self.open()
                self.assertEqual(restored, self.request("behavior-patterns/" + pattern_id))
                self.assertEqual(
                    receipt, self.request("behavior-patterns/evidence", confirmation, command=command)
                )
                self.assertEqual(2, self.request("messages/" + source_ids[0])["revision"])
            finally:
                self.close()
                self.root = original_root
