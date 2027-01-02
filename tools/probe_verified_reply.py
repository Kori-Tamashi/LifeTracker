#!/usr/bin/env python3
"""Replay saved synthetic replies through citation and local entailment checks."""

import argparse
import hashlib
import json
import subprocess
import tempfile
import time
import urllib.parse
import urllib.request
from pathlib import Path

from judgment_probability import probability_guard
from probe_grounded_reply import NoRedirect
from probe_reply_entailment import ANSWER_INSTRUCTION, INSTRUCTION, parse_judgment

ROOT = Path(__file__).resolve().parents[1]
REFUSAL = "Не удалось подтвердить ответ по записям. Уточните вопрос или проверьте источники."


def check_reply(raw, sources, validate, judge, answer_judge=None):
    """Return an entire checked answer or a fixed refusal, never unchecked model text."""
    result = {"status": "refused", "display_text": REFUSAL, "checks": [], "error": None}
    try:
        indexed = {source["source_id"]: source for source in sources}
        if len(indexed) != len(sources):
            raise ValueError("Duplicate authoritative source IDs.")
        validated = validate(raw, {key: source["quote"] for key, source in indexed.items()})
        claims = validated["claims"]
        if not claims:
            return result
        for claim in claims:
            ids = list(dict.fromkeys(item["source_id"] for item in claim["citations"]))
            # Preserve attribution, negation and episode context outside short citation excerpts.
            evidence = [indexed[key] for key in ids]
            judgment = judge(claim["text"], evidence)
            result["checks"].append({"claim": claim["text"], **judgment})
            if judgment.get("error"):
                result["error"] = judgment["error"]
                return result
        if all(check["supported"] is True for check in result["checks"]):
            text = "\n".join(claim["text"] for claim in claims)
            if answer_judge is not None:
                result["answer_check"] = answer_judge(text, sources)
                if result["answer_check"].get("error"):
                    result["error"] = result["answer_check"]["error"]
                    return result
                if result["answer_check"]["supported"] is not True:
                    return result
            result["status"] = "accepted_by_experimental_verifier"
            result["display_text"] = text
        # Model-generated clarification can itself contain unchecked factual presuppositions.
    except (OSError, ValueError, KeyError, IndexError, TypeError, subprocess.SubprocessError) as error:
        result["error"] = type(error).__name__ + ": " + str(error)
    return result


def validate_citations(raw, sources):
    binary = ROOT / "tools/qualification/journal-retrieval/bin/Debug/net10.0/JournalRetrievalProbe.dll"
    with tempfile.TemporaryDirectory(prefix="lifetracker-verified-reply-") as temporary:
        directory = Path(temporary)
        reply_path, sources_path = directory / "reply.json", directory / "sources.json"
        reply_path.write_text(raw)
        sources_path.write_text(json.dumps(sources, ensure_ascii=False))
        run = subprocess.run(
            ["dotnet", str(binary), "--validate-grounded-reply", str(reply_path), str(sources_path)],
            capture_output=True,
            text=True,
            timeout=10,
            cwd=ROOT,
        )
        if run.returncode:
            raise ValueError("Citation contract rejected the response.")
        return json.loads(run.stdout)


def request_judgment(
    opener,
    endpoint,
    claim,
    sources,
    question=None,
    max_tokens=64,
    min_true_probability=None,
    evidence_first=False,
    evidence_schema=False,
    canonical_evidence=False,
):
    if canonical_evidence and (
        not evidence_first or not evidence_schema or min_true_probability != 0.9 or max_tokens != 1024
    ):
        raise ValueError("Canonical evidence requires strict schema, 1024 tokens and the 0.90 floor.")
    content = {"claim": claim, "sources": sources}
    instruction = INSTRUCTION
    if question is not None:
        content = {"question": question, "answer": claim, "sources": sources}
        instruction = ANSWER_INSTRUCTION
    if evidence_first:
        from evidence_judgment import instruction as evidence_instruction

        instruction = evidence_instruction("answer" if question is not None else "entailment")
    payload = {
        "messages": [
            {"role": "system", "content": instruction},
            {"role": "user", "content": json.dumps(content, ensure_ascii=False)},
        ],
        "temperature": 0,
        "seed": 42,
        "max_tokens": max_tokens,
        "stream": False,
        "response_format": {"type": "json_object"},
    }
    if evidence_schema:
        if not evidence_first:
            raise ValueError("Schema mode requires evidence-first checks.")
        from evidence_judgment import evidence_response_format

        payload["response_format"] = evidence_response_format()
    if canonical_evidence:
        from canonical_source_contract import canonical_evidence_response_format

        payload["response_format"] = canonical_evidence_response_format(
            sources, "answer" if question is not None else "entailment"
        )
    if min_true_probability is not None:
        payload.update(logprobs=True, top_logprobs=2, post_sampling_probs=False)
    started = time.perf_counter()
    request = urllib.request.Request(
        endpoint.rstrip("/") + "/v1/chat/completions",
        data=json.dumps(payload).encode(),
        headers={"Content-Type": "application/json"},
    )
    with opener.open(request, timeout=30) as response:
        limit = 1_048_576 if evidence_first else 65536
        body = response.read(limit + 1)
    if len(body) > limit:
        raise ValueError("Response size exceeded.")
    response = json.loads(body)
    raw = response["choices"][0]["message"]["content"]
    result = {
        "supported": None,
        "raw": raw,
        "model_response": response,
        "elapsed_ms": (time.perf_counter() - started) * 1000,
    }
    if canonical_evidence:
        result["canonical_evidence"] = True
        result["response_format_sha256"] = hashlib.sha256(
            json.dumps(payload["response_format"], ensure_ascii=False, sort_keys=True).encode()
        ).hexdigest()
    try:
        if evidence_first:
            from evidence_judgment import checked_judgment

            guarded = checked_judgment(
                response, raw, claim, sources, "answer" if question is not None else "entailment"
            )
            result.update(guarded)
            result["supported"] = guarded["judgment"]
            return result
        decision = parse_judgment(raw)
        result["supported"] = decision
        if min_true_probability is not None:
            result["native_logprobs"] = response["choices"][0].get("logprobs")
            guarded = probability_guard(response, raw, decision, min_true_probability)
            result.update(guarded)
            result["supported"] = guarded["judgment"]
    except (ValueError, KeyError, IndexError, TypeError) as error:
        result["supported"] = None
        result["error"] = type(error).__name__ + ": " + str(error)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--endpoint", required=True)
    parser.add_argument("--min-true-probability", type=float, choices=(0.9,))
    parser.add_argument("--max-tokens", type=int, choices=(64, 384, 1024), default=64)
    parser.add_argument("--evidence-first", action="store_true")
    parser.add_argument("--evidence-schema", action="store_true")
    parser.add_argument("--canonical-evidence", action="store_true")
    parser.add_argument("--check-answer", action="store_true")
    parser.add_argument("--fixture", type=Path, required=True)
    parser.add_argument("--replies", type=Path, required=True)
    parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    if args.canonical_evidence and not (args.evidence_first and args.evidence_schema):
        parser.error("Canonical evidence requires schema and evidence-first checks.")
    if args.evidence_schema and not args.evidence_first:
        parser.error("Schema mode requires evidence-first checks.")
    if args.evidence_first and (args.max_tokens != 1024 or args.min_true_probability != 0.9):
        parser.error("Evidence-first requires the frozen 0.90 floor and 1024 tokens.")
    url = urllib.parse.urlsplit(args.endpoint)
    if (
        url.scheme != "http"
        or url.hostname != "127.0.0.1"
        or url.path not in ("", "/")
        or url.query
        or url.fragment
        or url.username
    ):
        parser.error("Use a plain loopback HTTP endpoint.")
    if args.report.exists():
        parser.error("Existing reports must not be replaced.")
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT).strip():
        parser.error("Use a clean committed checkout.")
    fixture_bytes, replies_bytes = args.fixture.read_bytes(), args.replies.read_bytes()
    fixture, replies = json.loads(fixture_bytes), json.loads(replies_bytes)
    if replies["fixture_sha256"] != hashlib.sha256(fixture_bytes).hexdigest():
        parser.error("Saved replies do not match the authoritative fixture.")
    cases = {case["id"]: case for case in fixture["cases"]}
    rows = replies["results"]
    if not rows or len(cases) != len(fixture["cases"]) or {row["id"] for row in rows} != set(cases):
        parser.error("Require all fixture cases, with unique IDs.")
    if len(rows) != len(cases):
        parser.error("Duplicate reply IDs.")
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    results = []
    for row in rows:
        result = check_reply(
            row["raw"],
            cases[row["id"]]["sources"],
            validate_citations,
            lambda claim, sources: request_judgment(
                opener,
                args.endpoint,
                claim,
                sources,
                max_tokens=args.max_tokens,
                min_true_probability=args.min_true_probability,
                evidence_first=args.evidence_first,
                evidence_schema=args.evidence_schema,
                canonical_evidence=args.canonical_evidence,
            ),
            (
                lambda answer, sources: request_judgment(
                    opener,
                    args.endpoint,
                    answer,
                    sources,
                    question=cases[row["id"]]["question"],
                    max_tokens=args.max_tokens,
                    min_true_probability=args.min_true_probability,
                    evidence_first=args.evidence_first,
                    evidence_schema=args.evidence_schema,
                    canonical_evidence=args.canonical_evidence,
                )
            )
            if args.check_answer
            else None,
        )
        results.append({"id": row["id"], **result})
    entailment_instruction, answer_instruction = INSTRUCTION, ANSWER_INSTRUCTION
    if args.evidence_first:
        from evidence_judgment import instruction as evidence_instruction

        entailment_instruction, answer_instruction = (
            evidence_instruction("entailment"),
            evidence_instruction("answer"),
        )
    report = {
        "format": 1,
        "scope": "Saved-generation replay; no retrieval, new generation, GUI or product qualification",
        "source_revision": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
        "fixture_sha256": hashlib.sha256(fixture_bytes).hexdigest(),
        "replies_sha256": hashlib.sha256(replies_bytes).hexdigest(),
        "instruction_sha256": hashlib.sha256(entailment_instruction.encode()).hexdigest(),
        "results": results,
        "answer_adequacy_enabled": args.check_answer,
        "evidence_first": args.evidence_first,
        "evidence_schema": args.evidence_schema,
        "max_tokens": args.max_tokens,
        "minimum_true_probability": args.min_true_probability,
        "answer_instruction_sha256": hashlib.sha256(answer_instruction.encode()).hexdigest()
        if args.check_answer
        else None,
        "semantic_verified": False,
    }
    if args.canonical_evidence:
        report["canonical_evidence"] = True
    with args.report.open("x") as output:
        json.dump(report, output, ensure_ascii=False, indent=2)
        output.write("\n")
    return int(any(row["error"] for row in results))


if __name__ == "__main__":
    raise SystemExit(main())
