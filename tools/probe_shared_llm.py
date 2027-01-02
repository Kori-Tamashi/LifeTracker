#!/usr/bin/env python3
"""One pinned local model process for generation and verification, without release claims."""

import argparse
import hashlib
import json
import socket
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

from judgment_probability import probability_guard
from probe_reply_entailment import parse_judgment

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "tools/qualification/journal-retrieval/shared-gemma-v1.json"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def case_rows(report, fixture):
    rows = report.get("results", [])
    expected = {case["id"]: case for case in fixture["cases"]}
    if len(rows) != len(expected) or len(expected) != len(fixture["cases"]):
        raise ValueError("Missing or duplicate cases.")
    actual = {row["id"]: row for row in rows}
    if len(actual) != len(rows) or set(actual) != set(expected):
        raise ValueError("Case identity mismatch.")
    return actual, expected


def labeled_gate(report, fixture):
    rows, expected = case_rows(report, fixture)
    for identity, row in rows.items():
        if row.get("error") or type(row.get("judgment")) is not bool:
            return False
        if report.get("evidence_first"):
            from evidence_judgment import checked_judgment

            case = expected[identity]
            checked = checked_judgment(
                row["model_response"], row["raw"], case["claim"], case["sources"], report["criterion"]
            )
        else:
            checked = probability_guard(
                {"choices": [{"logprobs": row.get("native_logprobs")}]},
                row["raw"],
                parse_judgment(row["raw"]),
                0.9,
            )
        if row["judgment"] != checked["judgment"] or row["judgment"] != expected[identity]["expected"]:
            return False
    return bool(rows)


def assess(task, report, fixture):
    if task["kind"] == "labeled":
        return labeled_gate(report, fixture)
    rows, _ = case_rows(report, fixture)
    if any(row.get("error") for row in rows.values()):
        return False
    if task["kind"] == "generation":
        return all(isinstance(row.get("validated"), dict) for row in rows.values())
    return all(row["status"] == "accepted_by_experimental_verifier" for row in rows.values())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, default=MANIFEST)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists():
        parser.error("Existing reports must not be replaced.")
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT).strip():
        parser.error("Use a clean committed checkout.")
    manifest = json.loads(args.manifest.read_text())
    if manifest.get("canonical_evidence") and not (
        manifest.get("evidence_first") and manifest.get("evidence_schema")
    ):
        parser.error("Canonical evidence requires strict schema and evidence-first checks.")
    if (
        args.model.stat().st_size != manifest["model"]["bytes"]
        or digest(args.model) != manifest["model"]["sha256"]
    ):
        parser.error("Model identity mismatch.")
    for file in manifest["runtime_files"]:
        if digest(args.runtime / file["name"]) != file["sha256"]:
            parser.error("Runtime identity mismatch.")
    for path, expected_hash in manifest["input_sha256"].items():
        if digest(ROOT / path) != expected_hash:
            parser.error("Input identity mismatch: " + path)
    budget = json.loads((ROOT / manifest["budget"]).read_text())
    if not budget["within_budget"] or budget["total_bytes"] > 10_000_000_000:
        parser.error("Installation inventory exceeds the owner budget.")
    params = manifest["parameters"]
    if (
        params["temperature"] != 0
        or params["seed"] != 42
        or params["minimum_true_verdict_probability"] != 0.9
    ):
        parser.error("This frozen probe requires temperature=0, seed=42 and the 0.90 floor.")
    if (
        params["verifier_max_tokens"] != (1024 if manifest.get("evidence_first") else 64)
        or params["generation_max_tokens"] != 512
    ):
        parser.error("Token limits differ from the frozen child probes.")
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    endpoint = f"http://127.0.0.1:{port}"
    args.output.mkdir(parents=True, exist_ok=False)
    run = {
        "source_revision": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
        "manifest_sha256": digest(args.manifest),
        "model_sha256": manifest["model"]["sha256"],
        "budget_bytes": budget["total_bytes"],
        "parameters": manifest["parameters"],
        "model_processes_started": 0,
        "tasks": [],
        "gate_passed": False,
        "semantic_verified": False,
        "manual_review_required": True,
    }
    started = time.perf_counter()
    command = [
        str(args.runtime / "llama-server"),
        "-m",
        str(args.model),
        "--host",
        "127.0.0.1",
        "--port",
        str(port),
        "--cors-origins",
        endpoint,
        "--no-webui",
        "--alias",
        params["alias"],
        "-c",
        str(params["context"]),
        "-np",
        str(params["parallel"]),
        "-t",
        str(params["threads"]),
        "-ngl",
        str(params["gpu_layers"]),
        "--reasoning",
        params["reasoning"],
        "--reasoning-budget",
        str(params["reasoning_budget"]),
    ]
    with (args.output / "model.log").open("x") as log:
        process = subprocess.Popen(command, stdout=log, stderr=subprocess.STDOUT)
        run["model_processes_started"] += 1
        try:
            opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
            deadline = time.monotonic() + 90
            while True:
                if process.poll() is not None:
                    raise RuntimeError("Model exited before readiness.")
                try:
                    with opener.open(endpoint + "/health", timeout=1) as response:
                        if json.load(response)["status"] == "ok":
                            break
                except (OSError, ValueError):
                    pass
                if time.monotonic() > deadline:
                    raise TimeoutError("Model readiness deadline exceeded.")
                time.sleep(0.2)
            run["ready_seconds"] = time.perf_counter() - started
            tasks = [{"name": "operability", "kind": "labeled", "fixture": manifest["smoke"]}] + manifest[
                "tasks"
            ]
            for task in tasks:
                task_result = {"name": task["name"], "passed": False}
                report_path = args.output / (task["name"] + ".json")
                fixture_path = ROOT / task["fixture"]
                if task["kind"] == "labeled":
                    tool = "probe_reply_entailment.py"
                    extra = [
                        "--criterion",
                        task.get("criterion", "entailment"),
                        "--min-true-probability",
                        "0.9",
                    ]
                elif task["kind"] == "generation":
                    tool, extra = "probe_grounded_reply.py", []
                else:
                    tool = "probe_verified_reply.py"
                    extra = [
                        "--replies",
                        str(args.output / (task.get("replies", "generation") + ".json")),
                        "--check-answer",
                        "--min-true-probability",
                        "0.9",
                    ]
                if manifest.get("assistant_voice") and task["kind"] == "generation":
                    extra += ["--assistant-voice"]
                if manifest.get("evidence_first") and task["kind"] != "generation":
                    extra += ["--evidence-first", "--max-tokens", "1024"]
                if manifest.get("evidence_schema") and task["kind"] != "generation":
                    extra += ["--evidence-schema"]
                if manifest.get("canonical_evidence") and task["kind"] != "generation":
                    extra += ["--canonical-evidence"]
                task_started = time.perf_counter()
                try:
                    result = subprocess.run(
                        [
                            sys.executable,
                            str(ROOT / "tools" / tool),
                            "--endpoint",
                            endpoint,
                            "--fixture",
                            str(fixture_path),
                            "--report",
                            str(report_path),
                            *extra,
                        ],
                        capture_output=True,
                        text=True,
                        timeout=1200,
                        cwd=ROOT,
                    )
                    (args.output / (task["name"] + ".stdout.log")).write_text(result.stdout)
                    (args.output / (task["name"] + ".stderr.log")).write_text(result.stderr)
                    task_result["exit_code"] = result.returncode
                    report = json.loads(report_path.read_text())
                    fixture = json.loads(fixture_path.read_text())
                    total = manifest.get("expected_case_totals", {}).get(task["name"], 3)
                    if len(fixture["cases"]) != total:
                        raise ValueError("Frozen case total mismatch.")
                    if task["kind"] == "labeled" and report["criterion"] != task.get(
                        "criterion", "entailment"
                    ):
                        raise ValueError("Criterion mismatch.")
                    if report["source_revision"] != run["source_revision"] or report[
                        "fixture_sha256"
                    ] != digest(fixture_path):
                        raise ValueError("Report provenance mismatch.")
                    task_result["passed"] = result.returncode == 0 and assess(task, report, fixture)
                    if "metrics" in report:
                        task_result["metrics"] = report["metrics"]
                    else:
                        task_result["cases"] = len(report["results"])
                        if task["kind"] == "verification":
                            task_result["accepted"] = sum(
                                row["status"] == "accepted_by_experimental_verifier"
                                for row in report["results"]
                            )
                except (
                    OSError,
                    ValueError,
                    KeyError,
                    IndexError,
                    TypeError,
                    subprocess.SubprocessError,
                ) as error:
                    task_result["error"] = type(error).__name__ + ": " + str(error)
                task_result["elapsed_seconds"] = time.perf_counter() - task_started
                run["tasks"].append(task_result)
                print(json.dumps(task_result), flush=True)
                if task["name"] == "operability" and not task_result["passed"]:
                    break
            run["gate_passed"] = len(run["tasks"]) == len(tasks) and all(
                task["passed"] for task in run["tasks"]
            )
        except (OSError, ValueError, KeyError, RuntimeError, TimeoutError) as error:
            run["error"] = type(error).__name__ + ": " + str(error)
        finally:
            process.terminate()
            try:
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
            run["model_process_stopped"] = process.poll() is not None
            run["wall_seconds"] = time.perf_counter() - started
            with (args.output / "run.json").open("x") as stream:
                json.dump(run, stream, ensure_ascii=False, indent=2)
                stream.write("\n")
    return 0 if run["gate_passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
