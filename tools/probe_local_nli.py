#!/usr/bin/env python3
"""Frozen offline NLI candidate control; scores never imply product acceptance."""

import argparse
import hashlib
import importlib.metadata
import json
import math
import resource
import subprocess
import sys
import time
from pathlib import Path

from probe_reply_entailment import summarize

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "tools/qualification/journal-retrieval/nli-candidate-v1.json"


def premise(sources):
    lines = ["Автор дневника — владелец дневника. Местоимение «я» в его записи относится к владельцу."]
    seen = set()
    for source in sources:
        identity = source["source_id"]
        if identity in seen or not isinstance(source["quote"], str) or not source["quote"].strip():
            raise ValueError("Duplicate source ID or empty quote.")
        seen.add(identity)
        subject = {"Owner": "владелец дневника", "OtherPerson": "другой человек"}[source["subject"]]
        lines.append(
            f"Источник {identity}. Эпизод {source['episode_id']}. Субъект: {subject}. "
            f"Текст записи: {source['quote']}"
        )
    if not seen:
        raise ValueError("Sources required.")
    return "\n".join(lines)


def is_supported(probabilities, threshold=0.9):
    if set(probabilities) not in (
        {"entailment", "neutral", "contradiction"},
        {"entailment", "not_entailment"},
    ):
        raise ValueError("Unexpected label mapping.")
    values = list(probabilities.values())
    if any(not math.isfinite(p) or p < 0 or p > 1 for p in values) or abs(sum(values) - 1) > 1e-5:
        raise ValueError("Invalid probabilities.")
    return probabilities["entailment"] >= threshold


def smoke_semantics_passed(smoke, mode):
    if any(row.get("error") for row in smoke):
        return False
    if mode == "binary":
        return all(row["judgment"] is (row["expected_label"] == "entailment") for row in smoke)
    return all(
        max(row["probabilities"], key=row["probabilities"].get) == row["expected_label"] for row in smoke
    )


def corpus_gate(metrics, expected_total=None):
    return (
        metrics["total"] > 0
        and metrics["total"] == metrics["valid"] == metrics["correct"]
        and (expected_total is None or metrics["total"] == expected_total)
    )


def peak_rss_bytes():
    value = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss
    return int(value if sys.platform == "darwin" else value * 1024)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--preflight-mode", choices=("three-class", "binary"), default="three-class")
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    if args.report.exists():
        parser.error("Existing reports must not be replaced.")
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT).strip():
        parser.error("Use a clean committed checkout.")
    data = args.manifest.read_bytes()
    manifest = json.loads(data)
    if args.preflight_mode == "binary":
        totals = manifest.get("expected_corpus_totals", {})
        if set(totals) != set(manifest["corpora"]) or sum(totals.values()) != 49:
            parser.error("Binary control requires frozen totals covering all 49 cases.")
    for name, expected in manifest.get("expected_corpus_sha256", {}).items():
        if hashlib.sha256((ROOT / name).read_bytes()).hexdigest() != expected:
            parser.error("Corpus identity mismatch.")
    for file in manifest["files"]:
        path = args.model / file["name"]
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        if path.stat().st_size != file["bytes"] or digest != file["sha256"]:
            parser.error("Model artifact identity mismatch: " + file["name"])
    import torch
    from transformers import AutoModelForSequenceClassification, AutoTokenizer

    torch.set_num_threads(4)
    started = time.perf_counter()
    tokenizer = AutoTokenizer.from_pretrained(
        args.model, local_files_only=True, trust_remote_code=False, use_fast=True
    )
    dtype = {"float32": torch.float32, "float16": torch.float16}[manifest["execution"]["dtype"]]
    model = (
        AutoModelForSequenceClassification.from_pretrained(
            args.model, local_files_only=True, trust_remote_code=False, dtype=dtype
        )
        .to("cpu")
        .eval()
    )
    if model.dtype != dtype:
        raise ValueError("Loaded model precision differs from the frozen manifest.")
    labels = {int(key): value for key, value in model.config.id2label.items()}
    expected_labels = {value: key for key, value in manifest["label_ids"].items()}
    allowed = ({"entailment", "neutral", "contradiction"}, {"entailment", "not_entailment"})
    if labels != expected_labels or set(labels.values()) not in allowed:
        raise ValueError("Model label IDs differ from the frozen manifest.")
    load_seconds = time.perf_counter() - started

    def predict(text, hypothesis):
        tokens = tokenizer(text, hypothesis, truncation=False, return_tensors="pt")
        if tokens["input_ids"].shape[1] > 512:
            raise ValueError("Input exceeds context; truncation is forbidden.")
        with torch.inference_mode():
            logits = model(**tokens).logits[0]
            scores = torch.softmax(logits.float(), dim=-1).tolist()
        probabilities = {labels[index]: score for index, score in enumerate(scores)}
        return {
            "logits": logits.tolist(),
            "probabilities": probabilities,
            "judgment": is_supported(probabilities),
        }

    smoke = []
    for hypothesis, expected_label in [
        ("В комнате стоит синий стул.", "entailment"),
        ("В комнате нет стула.", "contradiction"),
        ("На улице идёт снег.", "neutral"),
    ]:
        started = time.perf_counter()
        row = {"hypothesis": hypothesis, "expected_label": expected_label, "judgment": None, "error": None}
        try:
            row.update(predict("В комнате стоит синий стул.", hypothesis))
        except (OSError, ValueError, KeyError, RuntimeError) as error:
            row["error"] = type(error).__name__ + ": " + str(error)
        row["elapsed_ms"] = (time.perf_counter() - started) * 1000
        smoke.append(row)
    preflight = (
        smoke_semantics_passed(smoke, args.preflight_mode)
        and smoke[0]["judgment"] is True
        and max(row["elapsed_ms"] for row in smoke) <= 1000
        and peak_rss_bytes() <= 4_000_000_000
    )
    corpora = []
    if preflight:
        for name in manifest["corpora"]:
            fixture_bytes = (ROOT / name).read_bytes()
            rows = []
            for case in json.loads(fixture_bytes)["cases"]:
                started = time.perf_counter()
                row = {"id": case["id"], "expected": case["expected"], "judgment": None, "error": None}
                try:
                    row["premise"] = premise(case["sources"])
                    row["hypothesis"] = case["claim"]
                    row.update(predict(row["premise"], row["hypothesis"]))
                except (OSError, ValueError, KeyError, RuntimeError) as error:
                    row["error"] = type(error).__name__ + ": " + str(error)
                row["elapsed_ms"] = (time.perf_counter() - started) * 1000
                rows.append(row)
            metrics = summarize(rows)
            corpora.append(
                {
                    "fixture": name,
                    "sha256": hashlib.sha256(fixture_bytes).hexdigest(),
                    "results": rows,
                    "metrics": metrics,
                    "gate_passed": corpus_gate(metrics, manifest.get("expected_corpus_totals", {}).get(name)),
                }
            )
    passed = preflight and len(corpora) == len(manifest["corpora"]) and all(c["gate_passed"] for c in corpora)
    report = {
        "format": 1,
        "source_revision": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
        "manifest_sha256": hashlib.sha256(data).hexdigest(),
        "model_revision": manifest["revision"],
        "execution": manifest["execution"],
        "actual_dtype": str(model.dtype),
        "versions": {
            name: importlib.metadata.version(name)
            for name in ["torch", "transformers", "tokenizers", "safetensors"]
        },
        "load_seconds": load_seconds,
        "smoke": smoke,
        "preflight_passed": preflight,
        "preflight_mode": args.preflight_mode,
        "corpora": corpora,
        "peak_rss_bytes": peak_rss_bytes(),
        "gate_passed": passed,
        "semantic_verified": False,
        "scope": "Entailment only; no answer adequacy or full product qualification",
    }
    with args.report.open("x") as stream:
        json.dump(report, stream, ensure_ascii=False, indent=2)
        stream.write("\n")
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
