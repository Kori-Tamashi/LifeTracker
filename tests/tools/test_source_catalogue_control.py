import copy
import io
import json
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

import jsonschema

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools"))
import probe_grounded_extraction as probe
from extraction_grounding import SourceContext
from grounded_extraction_request import build_request, proposal_schema
from source_catalogue_control import line_catalogue, remap_claims, remap_refs, source_coverage


class CatalogueControlTests(unittest.TestCase):
    def test_nonoverlap_catalogue_is_lossless_including_unicode_and_blank_lines(self):
        text = "\n😀 Я гулял.\r\n\r\nЯ не пил.\n"
        context = line_catalogue("unicode", 1, text)
        self.assertEqual(text, "".join(s.quote for s in context.spans))
        self.assertEqual(0, context.spans[0].start)
        self.assertEqual(
            len(text.encode("utf-16-le")) // 2, context.spans[-1].start + context.spans[-1].length
        )
        self.assertTrue(all(a.start + a.length == b.start for a, b in zip(context.spans, context.spans[1:])))
        self.assertTrue(all(s.quote.strip() for s in context.spans))

    def test_all_gold_refs_remap_without_changing_truth_or_nonwhitespace_coverage(self):
        cases = json.loads((ROOT / "tests/fixtures/ai/owner-binding-model-development.json").read_text())
        for c in cases:
            with self.subTest(case=c["id"]):
                fence = probe.request_fence(c, "v3")
                original, old_body = build_request(fence, c["revision"], c["text"], "v3")
                partitioned, new_body = build_request(fence, c["revision"], c["text"], "v3", "lines")
                frozen = copy.deepcopy(c["claims"])
                mapped = remap_claims(original, partitioned, c["claims"])
                self.assertEqual(frozen, c["claims"])
                old_by_ref = {s.ref: s for s in original.spans}
                new_by_ref = {s.ref: s for s in partitioned.spans}
                for before, after in zip(frozen, mapped):
                    for refs_a, refs_b in [
                        (before["evidence_refs"], after["evidence_refs"]),
                        (before["owner_binding"]["evidence_refs"], after["owner_binding"]["evidence_refs"]),
                    ]:
                        self.assertEqual(
                            source_coverage(old_by_ref[r] for r in refs_a),
                            source_coverage(new_by_ref[r] for r in refs_b),
                        )
                    before.pop("evidence_refs")
                    after = copy.deepcopy(after)
                    after.pop("evidence_refs")
                    before["owner_binding"].pop("evidence_refs")
                    after["owner_binding"].pop("evidence_refs")
                    self.assertEqual(before, after)
                jsonschema.validate(
                    {"request_id": fence, "revision": c["revision"], "claims": mapped},
                    proposal_schema(partitioned, "v3"),
                )
                self.assertEqual(
                    c["text"],
                    "".join(s["text"] for s in json.loads(new_body["messages"][1]["content"])["sources"]),
                )
                self.assertEqual(original, build_request(fence, c["revision"], c["text"], "v3", "overlap")[0])
                self.assertEqual(old_body, build_request(fence, c["revision"], c["text"], "v3", "overlap")[1])

    def test_unrepresentable_partial_reference_is_rejected_not_broadened(self):
        old = SourceContext.from_utf16("partial", 1, "Я гулял.", [(0, 1)])
        new = line_catalogue("partial", 1, "Я гулял.")
        with self.assertRaises(ValueError):
            remap_refs(old, new, ["span-1"])

    def test_runner_scores_mapped_gold_and_keeps_annotation_out_of_payload(self):
        c = next(
            c
            for c in json.loads((ROOT / "tests/fixtures/ai/owner-binding-model-development.json").read_text())
            if c["id"] == "id03-two-episodes"
        )
        fence = probe.request_fence(c, "v3")
        old, _ = build_request(fence, c["revision"], c["text"], "v3")
        new, _ = build_request(fence, c["revision"], c["text"], "v3", "lines")
        output = {
            "request_id": fence,
            "revision": c["revision"],
            "claims": remap_claims(old, new, c["claims"]),
        }
        response = {"choices": [{"finish_reason": "stop", "message": {"content": json.dumps(output)}}]}
        with patch.object(
            probe.urllib.request.OpenerDirector,
            "open",
            return_value=io.BytesIO(json.dumps(response).encode()),
        ) as request:
            report = probe.run(
                "http://127.0.0.1:8080/v1/chat/completions",
                [c],
                contract_version="v3",
                metric_version="v2",
                catalogue_version="lines",
            )
        self.assertEqual(
            (1, 1, 1, 1),
            (report["valid"], report["relations_exact"], report["anchored_exact"], report["binding_exact"]),
        )
        self.assertFalse(report["qualified"])
        self.assertEqual("lines", report["catalogue_version"])
        payload = json.loads(json.loads(request.call_args.args[0].data)["messages"][1]["content"])
        self.assertEqual({"request_id", "revision", "sources"}, set(payload))


if __name__ == "__main__":
    unittest.main()
