import copy
import hashlib
import io
import json
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
import grounded_extraction_metrics as v1
import grounded_extraction_metrics_v2 as v2
from extraction_grounding import normalize
from grounded_extraction_request import PROMPT, PROMPTS, build_request


def claim(person="person-1", episode="episode-1", ref="span-1"):
    return {
        "action": "walk",
        "subject": "other",
        "subject_ref": person,
        "episode_ref": episode,
        "polarity": "affirmed",
        "modality": "reported_occurrence",
        "evidence_refs": [ref],
    }


class GroundedMetricsV2Tests(unittest.TestCase):
    def proposals(self, context, *claims):
        return normalize(
            context, {"request_id": context.request_id, "revision": context.revision, "claims": list(claims)}
        )

    def test_v1_prompt_and_fixture_are_frozen(self):
        self.assertEqual(
            "182de98c3138f0f1b346cbee7cd84cd4c83f1cd0e01d2819dd547f8b4322287e",
            hashlib.sha256(PROMPT.encode()).hexdigest(),
        )
        self.assertEqual(
            "314da9938deb103fc2d4ed2c624670896742b059e966babf147149917923702f",
            hashlib.sha256((ROOT / "tests/fixtures/ai/identity-development.json").read_bytes()).hexdigest(),
        )
        self.assertNotEqual(PROMPTS["v1"], PROMPTS["v2"])

    def test_episode_numbers_are_independent_between_people_but_not_within_one_person(self):
        context, _ = build_request("scope", 2, "Брат гулял. Сестра гуляла.")
        a = self.proposals(context, claim(), claim("person-2"))
        b = self.proposals(context, claim(episode="episode-8"), claim("person-2", "episode-9"))
        self.assertFalse(v1.compare(a, b)["relations_exact"])
        self.assertTrue(v2.compare(a, b)["relations_exact"])
        self.assertEqual(0, v2.episode_relation(a[0], a[1]))
        self.assertEqual(0, v2.episode_relation(a[0], self.proposals(context, claim(episode="episode-2"))[0]))

    def test_whitespace_coverage_is_ignored_without_discarding_extra_source_words(self):
        context, _ = build_request("coverage", 2, "Я гулял.\r\nЯ тренировался.")
        full = self.proposals(context, claim(ref="span-1"))
        lines = self.proposals(context, {**claim(), "evidence_refs": ["span-2", "span-3"]})
        short = self.proposals(context, claim(ref="span-2"))
        self.assertFalse(v1.compare(full, lines)["anchored_exact"])
        self.assertTrue(v2.compare(full, lines)["anchored_exact"])
        self.assertFalse(v2.compare(full, short)["anchored_exact"])

    def test_v2_counterexample_has_equal_labels_and_graph_but_wrong_text_binding(self):
        rows = json.loads((ROOT / "tests/fixtures/ai/identity-development-v2.json").read_text())
        self.assertEqual(13, len(rows))
        for row in rows:
            if row["reject"]:
                continue
            context, body = build_request(row["id"], row["revision"], row["text"], "v2")
            self.assertNotIn("claims", json.loads(body["messages"][1]["content"]))
            expected = self.proposals(context, *row["claims"])
            self.assertEqual(row["expected_count"], len(expected))
            self.assertTrue(all(p.review_required for p in expected))
            if row["id"] == "id05-unknown-person":
                self.assertEqual(
                    ("affirmed", True, False),
                    (expected[0].polarity, expected[0].identity_unresolved, expected[0].episode_ref is None),
                )
            if row["id"] == "id13-swapped-text-person":
                wrong = self.proposals(context, *row["counterexample"])
                result = v2.compare(expected, wrong)
                self.assertEqual((4, 0, 0), (result["tp"], result["fp"], result["fn"]))
                self.assertTrue(result["relations_exact"])
                self.assertFalse(result["anchored_exact"])
                renamed = copy.deepcopy(row["claims"])
                for c in renamed:
                    c["subject_ref"] = {"person-1": "person-7", "person-2": "person-9"}[c["subject_ref"]]
                self.assertTrue(
                    v2.compare(expected, self.proposals(context, *reversed(renamed)))["anchored_exact"]
                )

    def test_runner_selects_requested_versions_without_changing_v1_default(self):
        import probe_grounded_extraction as probe

        case = next(
            c
            for c in json.loads((ROOT / "tests/fixtures/ai/identity-development-v2.json").read_text())
            if c["id"] == "id04-two-people"
        )
        actual = copy.deepcopy(case["claims"])
        actual[0]["episode_ref"] = "episode-8"
        actual[1]["episode_ref"] = "episode-9"
        output = {"request_id": case["id"], "revision": case["revision"], "claims": actual}
        envelope = {"choices": [{"finish_reason": "stop", "message": {"content": json.dumps(output)}}]}
        for version, exact in (("v1", 0), ("v2", 1)):
            with (
                self.subTest(version=version),
                patch.object(
                    probe.urllib.request.OpenerDirector,
                    "open",
                    return_value=io.BytesIO(json.dumps(envelope).encode()),
                ) as request,
            ):
                kwargs = {} if version == "v1" else {"contract_version": "v2", "metric_version": "v2"}
                report = probe.run("http://127.0.0.1:8080/v1/chat/completions", [case], **kwargs)
                self.assertEqual(exact, report["relations_exact"])
                self.assertEqual(version, report["contract_version"])
                self.assertEqual(version, report["metric_version"])
                self.assertFalse(report["qualified"])
                system = json.loads(request.call_args.args[0].data)["messages"][0]["content"]
                self.assertTrue(system.startswith(PROMPTS[version]))


if __name__ == "__main__":
    unittest.main()
