import io
import json
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
import probe_grounded_extraction as probe
from extraction_grounding import normalize
from grounded_extraction_metrics import canonical_graph, compare
from grounded_extraction_request import build_request


def claim(action="walk", person="person-1", episode="episode-1", ref="span-1"):
    return {
        "action": action,
        "subject": "other",
        "subject_ref": person,
        "episode_ref": episode,
        "polarity": "affirmed",
        "modality": "reported_occurrence",
        "evidence_refs": [ref],
    }


class GroundedMetricsTests(unittest.TestCase):
    def setUp(self):
        self.context, _ = build_request("metrics", 2, "Брат гулял.\nБрат тренировался.")

    def proposals(self, *claims):
        return normalize(self.context, {"request_id": "metrics", "revision": 2, "claims": list(claims)})

    def test_alias_renaming_and_output_order_preserve_relations(self):
        a = self.proposals(claim(ref="span-2"), claim("exercise", episode="episode-2", ref="span-3"))
        b = self.proposals(
            claim("exercise", "person-7", "episode-9", "span-3"),
            claim(person="person-7", episode="episode-4", ref="span-2"),
        )
        self.assertEqual(canonical_graph(a, True), canonical_graph(b, True))

    def test_same_count_and_labels_do_not_hide_wrong_person_link(self):
        a = self.proposals(claim(), claim("exercise", episode="episode-2"))
        b = self.proposals(claim(), claim("exercise", "person-2", "episode-2"))
        result = compare(a, b)
        self.assertEqual((2, 0, 0), (result["tp"], result["fp"], result["fn"]))
        self.assertFalse(result["relations_exact"])

    def test_broad_source_does_not_count_as_exact_anchored_evidence(self):
        a = self.proposals(claim(ref="span-2"))
        b = self.proposals(claim(ref="span-1"))
        self.assertTrue(compare(a, b)["relations_exact"])
        self.assertFalse(compare(a, b)["anchored_exact"])

    def test_unknown_does_not_match_resolved_identity(self):
        a = self.proposals(claim(person=None, episode=None))
        b = self.proposals(claim())
        self.assertFalse(compare(a, b)["relations_exact"])
        self.assertEqual(1, compare(b, a)["identity_unresolved"])

    def test_graph_bound_fails_closed_without_truncating_label_errors(self):
        expected = self.proposals(claim())
        actual = self.proposals(*(claim(episode=f"episode-{i}") for i in range(1, 8)))
        result = compare(expected, actual)
        self.assertFalse(result["graph_comparable"])
        self.assertFalse(result["relations_exact"])
        self.assertEqual(6, result["fp"])

    def test_runner_never_sends_expected_identity_or_counts_invalid_as_success(self):
        case = {
            "id": "metrics",
            "revision": 2,
            "text": "Я гулял.",
            "claims": [{**claim(person="owner"), "subject": "owner"}],
            "reject": False,
            "rationale": "SECRET ANNOTATION",
        }
        content = json.dumps({"request_id": "foreign", "revision": 2, "claims": []})
        response = {"choices": [{"finish_reason": "stop", "message": {"content": content}}]}
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(response).encode()),
        ) as request:
            report = probe.run("http://127.0.0.1:8080/v1/chat/completions", [case])
        payload = json.loads(json.loads(request.call_args.args[0].data)["messages"][1]["content"])
        self.assertNotIn("claims", payload)
        self.assertNotIn("SECRET ANNOTATION", str(payload))
        self.assertEqual(0, report["valid"])
        self.assertEqual(1, report["fn"])
        self.assertEqual("schema", report["cases"][0]["failure_stage"])
        self.assertFalse(report["qualified"])


if __name__ == "__main__":
    unittest.main()
