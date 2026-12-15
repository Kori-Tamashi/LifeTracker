"""Synthetic loopback evaluation of grounded proposals; never enables inference."""

import argparse
import hashlib
import json
import time
import urllib.request
from pathlib import Path

import jsonschema
from extraction_grounding import normalize
from extraction_owner_binding import normalize_owner_binding, owner_dispositions
from grounded_extraction_metrics import compare
from grounded_extraction_metrics_v2 import compare as compare_v2
from grounded_extraction_request import (
    PROMPTS,
    SCHEMA_VERSIONS,
    build_request,
    proposal_schema,
    source_catalogue,
)
from owner_binding_metrics import binding_exact
from probe_local_extraction import NoRedirect, endpoint
from source_catalogue_control import remap_claims


def request_fence(case, contract_version):
    if contract_version != "v3":
        return case["id"]
    material = json.dumps({k: case[k] for k in ("id", "revision", "text")}, sort_keys=True).encode()
    return "request-" + hashlib.sha256(material).hexdigest()[:24]


def evaluate_case(
    opener, url, case, timeout, contract_version="v1", metric_version="v1", catalogue_version="overlap"
):
    scoring = compare if metric_version == "v1" else compare_v2
    context, body = build_request(
        request_fence(case, contract_version),
        case["revision"],
        case["text"],
        contract_version,
        catalogue_version,
    )
    expected_claims = case["claims"]
    if catalogue_version == "lines":
        original = source_catalogue(context.request_id, context.revision, case["text"])
        expected_claims = remap_claims(original, context, expected_claims)
    expected_output = {
        "request_id": context.request_id,
        "revision": context.revision,
        "claims": expected_claims,
    }
    if contract_version == "v3":
        expected = normalize_owner_binding(context, expected_output).proposals
    else:
        expected = normalize(context, expected_output)
    encoded = json.dumps(body).encode()
    row = {
        "id": case["id"],
        "valid": False,
        "request_sha256": hashlib.sha256(encoded).hexdigest(),
        "expected_mapping_sha256": hashlib.sha256(
            json.dumps(expected_output, sort_keys=True).encode()
        ).hexdigest(),
    }
    stage = "http"
    started = time.monotonic()
    try:
        request = urllib.request.Request(url, encoded, {"Content-Type": "application/json"})
        with opener.open(request, timeout=timeout) as response:
            raw = response.read(1048577)
        stage = "response_size"
        if len(raw) > 1048576:
            raise ValueError("Response exceeds 1 MiB")
        stage = "envelope_json"
        choice = json.loads(raw)["choices"][0]
        stage = "completion"
        content = choice["message"]["content"]
        if isinstance(content, str):
            row["content"] = content[:8192]
            row["content_truncated"] = len(content) > 8192
        row["finish_reason"] = str(choice["finish_reason"])[:64]
        if choice["finish_reason"] != "stop":
            raise ValueError("Incomplete generation")
        stage = "result_json"
        output = json.loads(content)
        stage = "schema"
        jsonschema.validate(output, proposal_schema(context, contract_version))
        stage = "normalize"
        if contract_version == "v3":
            actual = normalize_owner_binding(context, output).proposals
        else:
            actual = normalize(context, output)
        row.update(valid=True, result=output, metrics=scoring(expected, actual))
        if contract_version == "v3":
            row["binding_exact"] = binding_exact(context, expected_output, output)
            row["owner_dispositions"] = owner_dispositions(expected, actual)
            row["binding_semantics_verified"] = False
    except (ValueError, KeyError, IndexError, TypeError, OSError, jsonschema.ValidationError) as error:
        row.update(error=type(error).__name__, failure_stage=stage, metrics=scoring(expected, ()))
        if stage == "normalize" and isinstance(error, ValueError):
            row["validation_error"] = str(error)[:256]
    row["seconds"] = round(time.monotonic() - started, 3)
    return row


def run(url, corpus, timeout=60, contract_version="v1", metric_version="v1", catalogue_version="overlap"):
    if (
        contract_version not in PROMPTS
        or metric_version not in {"v1", "v2"}
        or catalogue_version not in {"overlap", "lines"}
    ):
        raise ValueError("Unknown contract or metric version")
    cases = [case for case in corpus if not case["reject"]]
    if not cases or len({c["id"] for c in cases}) != len(cases):
        raise ValueError("Nonempty unique semantic cases required")
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    rows = [
        evaluate_case(opener, url, case, timeout, contract_version, metric_version, catalogue_version)
        for case in cases
    ]
    report = {
        "qualified": False,
        "scope": "synthetic identity development, not Q-AI-TEXT",
        "schema_version": SCHEMA_VERSIONS[contract_version],
        "contract_version": contract_version,
        "metric_version": metric_version,
        "catalogue_version": catalogue_version,
        "prompt_sha256": hashlib.sha256(PROMPTS[contract_version].encode()).hexdigest(),
        "semantic_cases": len(cases),
        "contract_rejection_fixtures": len(corpus) - len(cases),
        "valid": sum(r["valid"] for r in rows),
        "relations_exact": sum(r["valid"] and r["metrics"]["relations_exact"] for r in rows),
        "anchored_exact": sum(r["valid"] and r["metrics"]["anchored_exact"] for r in rows),
        "tp": sum(r["metrics"]["tp"] for r in rows),
        "fp": sum(r["metrics"]["fp"] for r in rows),
        "fn": sum(r["metrics"]["fn"] for r in rows),
        "cases": rows,
    }

    if contract_version == "v3":
        report["binding_exact"] = sum(r["valid"] and r.get("binding_exact", False) for r in rows)
        report["unsupported_owner_labels"] = sum(
            r.get("owner_dispositions", {}).get("unsupported_owner_labels", 0) for r in rows
        )
        report["conservative_unknown_label_matches"] = sum(
            r.get("owner_dispositions", {}).get("conservative_unknown_label_matches", 0) for r in rows
        )
        report["invalid_owner_outputs_unscored"] = sum(not r["valid"] for r in rows)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--endpoint", required=True)
    parser.add_argument("--corpus", type=Path, required=True)
    parser.add_argument("--report", type=Path, required=True)
    parser.add_argument("--contract-version", choices=["v1", "v2", "v3"], default="v1")
    parser.add_argument("--metric-version", choices=["v1", "v2"], default="v1")
    parser.add_argument("--catalogue-version", choices=["overlap", "lines"], default="overlap")
    args = parser.parse_args()
    url = endpoint(args.endpoint)
    if args.report.exists():
        raise ValueError("Refusing to overwrite report")
    raw = args.corpus.read_bytes()
    report = run(
        url,
        json.loads(raw),
        contract_version=args.contract_version,
        metric_version=args.metric_version,
        catalogue_version=args.catalogue_version,
    )
    report["corpus_sha256"] = hashlib.sha256(raw).hexdigest()
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n")
    print(json.dumps({k: v for k, v in report.items() if k != "cases"}))
    return 0 if report["valid"] == report["semantic_cases"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
