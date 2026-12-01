"""Owner journeys through a real process and public HTTP only; synthetic profiles."""

import json
import os
import sys
import tempfile
import unittest
from datetime import datetime, timezone
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request
from uuid import uuid4

sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "tools"))
from smoke_local_api import OPENER, start, stop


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
