#!/usr/bin/env python3
"""Frozen native BGE comparison and real Core retrieval; never release acceptance."""

import argparse
import hashlib
import json
import math
import os
import secrets
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from pathlib import Path

from native_journal_embedding_server import NativeEncoder, NoRedirect

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "tools/qualification/journal-retrieval/native-bge-v1.json"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def unused_port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def comparison(reference, native, count):
    if any(len(data[key]) != count for data in [reference, native] for key in ["tokens", "vectors"]):
        raise ValueError("Incomplete vector comparison.")
    rows = []
    for i in range(count):
        a, b = reference["vectors"][i], native["vectors"][i]
        if len(a) != 1024 or len(b) != 1024 or any(not math.isfinite(v) for v in a + b):
            raise ValueError("Invalid comparison vector.")
        na, nb = (math.sqrt(math.fsum(v * v for v in vector)) for vector in [a, b])
        cosine = math.fsum(x * y for x, y in zip(a, b, strict=True)) / (na * nb) if na * nb else 0
        rows.append(
            {
                "index": i,
                "tokens_equal": reference["tokens"][i] == native["tokens"][i],
                "cosine": cosine,
                "reference_norm": na,
                "native_norm": nb,
                "passed": reference["tokens"][i] == native["tokens"][i]
                and cosine >= 0.999
                and abs(na - 1) <= 1e-4
                and abs(nb - 1) <= 1e-4,
            }
        )
    return {"results": rows, "passed": all(r["passed"] for r in rows)}


def retrieval_gate(report, fixture):
    rows = report["results"]
    if len(rows) != len(fixture["queries"]) or {r["index"] for r in rows} != set(range(len(rows))):
        return False
    entries = {e["id"]: e for e in fixture["entries"]}
    for row in rows:
        q = fixture["queries"][row["index"]]
        ids = row["returned"]
        if row["error"] or row["invalid"] or len(ids) > 8 or len(set(ids)) != len(ids):
            return False
        if row["expected"] != q["expected"] or not set(q["expected"]) <= set(ids):
            return False
        for identity in ids:
            e = entries.get(identity)
            if (
                e is None
                or identity in fixture["forbidden"]
                or e["profile"] != fixture["profile"]
                or e["status"] != "accepted"
            ):
                return False
            if q["person"] is not None and e["person"] != q["person"]:
                return False
    return report["failures"] == 0 and report["recall_at_8"] == 1


def save(path, data):
    with path.open("x") as stream:
        json.dump(data, stream, ensure_ascii=False, separators=(",", ":"))
        stream.write("\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--reference", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    if args.output.exists() or subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT).strip():
        parser.error("Require a new output directory and clean committed checkout.")
    manifest = json.loads(MANIFEST.read_text())
    if (
        args.model.stat().st_size != manifest["model"]["bytes"]
        or digest(args.model) != manifest["model"]["sha256"]
    ):
        parser.error("Native weight identity mismatch.")
    for file in manifest["runtime_files"]:
        if digest(args.runtime / file["name"]) != file["sha256"]:
            parser.error("Runtime identity mismatch.")
    for path, expected in manifest["input_sha256"].items():
        if digest(ROOT / path) != expected:
            parser.error("Frozen input identity mismatch: " + path)
    args.output.mkdir(parents=True, exist_ok=False)
    run = {
        "source_revision": subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip(),
        "manifest_sha256": digest(MANIFEST),
        "model_sha256": manifest["model"]["sha256"],
        "phases": [],
        "passed": False,
        "semantic_verified": False,
        "processes_started": 0,
    }
    native_port, bridge_port = unused_port(), unused_port()
    token = secrets.token_urlsafe(32)
    env = {**os.environ, "LIFETRACKER_EXPERIMENTAL_JOURNAL_ENCODER_TOKEN": token}
    processes = []
    logs = []
    started = time.perf_counter()
    try:
        with tempfile.TemporaryDirectory(prefix="lifetracker-native-key-") as temporary:
            key = Path(temporary) / "key"
            key.write_text(token + "\n")
            key.chmod(0o600)
            log = (args.output / "native.log").open("x")
            logs.append(log)
            native = subprocess.Popen(
                [
                    str(args.runtime / "llama-server"),
                    "-m",
                    str(args.model),
                    "--host",
                    "127.0.0.1",
                    "--port",
                    str(native_port),
                    "--api-key-file",
                    str(key),
                    "--alias",
                    "lifetracker-native-bge-v1",
                    "--no-webui",
                    "--embedding",
                    "--pooling",
                    "cls",
                    "-c",
                    "512",
                    "-b",
                    "512",
                    "-ub",
                    "512",
                    "-np",
                    "1",
                    "-t",
                    "4",
                    "-ngl",
                    "99",
                ],
                stdout=log,
                stderr=subprocess.STDOUT,
            )
            processes.append(native)
            run["processes_started"] += 1
            opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
            deadline = time.monotonic() + 90
            while True:
                if native.poll() is not None:
                    raise RuntimeError("Native model exited before readiness.")
                try:
                    with opener.open(f"http://127.0.0.1:{native_port}/health", timeout=1) as response:
                        if json.load(response)["status"] == "ok":
                            break
                except (OSError, ValueError):
                    pass
                if time.monotonic() > deadline:
                    raise TimeoutError("Native readiness timed out.")
                time.sleep(0.2)
            run["native_ready_seconds"] = time.perf_counter() - started
            client = NativeEncoder(native_port, token)
            smoke = ["Синий стул.", "Прогулка у реки.", "Книга и библиотека."]
            client(smoke)
            unauth = urllib.request.Request(
                f"http://127.0.0.1:{native_port}/v1/embeddings",
                data=b'{"input":"synthetic"}',
                headers={"Content-Type": "application/json"},
            )
            try:
                opener.open(unauth, timeout=5)
                raise ValueError("Native endpoint accepted missing authentication.")
            except urllib.error.HTTPError as error:
                if error.code != 401:
                    raise
            run["phases"].append(
                {"name": "operability", "passed": True, "cases": 3, "unauthorized_status": 401}
            )
            print(json.dumps(run["phases"][-1]), flush=True)
            inputs = ROOT / manifest["comparison_inputs"]
            reference_path = args.output / "reference.json"
            subprocess.run(
                [
                    sys.executable,
                    str(ROOT / "tools/probe_embedding_reference.py"),
                    "--model",
                    str(args.reference),
                    "--inputs",
                    str(inputs),
                    "--report",
                    str(reference_path),
                ],
                stdout=subprocess.DEVNULL,
                stderr=(args.output / "reference.log").open("x"),
                timeout=300,
                check=True,
                cwd=ROOT,
            )
            texts = json.loads(inputs.read_text())["texts"]
            vectors = []
            for start in range(0, len(texts), 8):
                vectors.extend(client(texts[start : start + 8]))
            native_data = {"tokens": [client.tokens(text) for text in texts], "vectors": vectors}
            save(args.output / "vectors.json", native_data)
            checked = comparison(json.loads(reference_path.read_text()), native_data, len(texts))
            save(args.output / "comparison.json", checked)
            run["phases"].append(
                {
                    "name": "comparison",
                    "passed": checked["passed"],
                    "cases": len(texts),
                    "minimum_cosine": min(r["cosine"] for r in checked["results"]),
                    "tokenization_mismatches": sum(not r["tokens_equal"] for r in checked["results"]),
                }
            )
            print(json.dumps(run["phases"][-1]), flush=True)
            log = (args.output / "bridge.log").open("x")
            logs.append(log)
            bridge = subprocess.Popen(
                [
                    sys.executable,
                    "-S",
                    str(ROOT / "tools/native_journal_embedding_server.py"),
                    "--native-port",
                    str(native_port),
                    "--port",
                    str(bridge_port),
                ],
                stdout=log,
                stderr=subprocess.STDOUT,
                env=env,
                cwd=ROOT,
            )
            processes.append(bridge)
            run["processes_started"] += 1
            deadline = time.monotonic() + 20
            while "Journal encoder:" not in (args.output / "bridge.log").read_text():
                if bridge.poll() is not None:
                    raise RuntimeError("Stdlib bridge exited.")
                if time.monotonic() > deadline:
                    raise TimeoutError("Bridge readiness timed out.")
                time.sleep(0.1)
            for task in manifest["retrieval"]:
                phase_start = time.perf_counter()
                report = args.output / (task["name"] + ".json")
                result = subprocess.run(
                    [
                        "dotnet",
                        str(
                            ROOT
                            / "tools/qualification/journal-retrieval/bin/Debug/net10.0/JournalRetrievalProbe.dll"
                        ),
                        str(ROOT / task["fixture"]),
                        str(bridge_port),
                        str(report),
                    ],
                    env=env,
                    cwd=ROOT,
                    stdout=subprocess.PIPE,
                    stderr=subprocess.PIPE,
                    text=True,
                    timeout=300,
                )
                (args.output / (task["name"] + ".stderr.log")).write_text(result.stderr)
                data = json.loads(report.read_text())
                fixture = json.loads((ROOT / task["fixture"]).read_text())
                if data["source_revision"] != run["source_revision"] or data["corpus_sha256"] != digest(
                    ROOT / task["fixture"]
                ):
                    raise ValueError("Core report provenance mismatch.")
                run["phases"].append(
                    {
                        "name": task["name"],
                        "passed": result.returncode == 0 and retrieval_gate(data, fixture),
                        "exit_code": result.returncode,
                        "recall_at_8": data["recall_at_8"],
                        "failures": data["failures"],
                        "entries": len(fixture["entries"]),
                        "queries": len(fixture["queries"]),
                        "elapsed_seconds": time.perf_counter() - phase_start,
                    }
                )
                print(json.dumps(run["phases"][-1]), flush=True)
            run["passed"] = len(run["phases"]) == 2 + len(manifest["retrieval"]) and all(
                p["passed"] for p in run["phases"]
            )
    except (OSError, ValueError, KeyError, TypeError, RuntimeError, subprocess.SubprocessError) as error:
        run["error"] = type(error).__name__ + ": " + str(error)
    finally:
        for process in reversed(processes):
            if process.poll() is None:
                process.terminate()
            try:
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
        for log in logs:
            log.close()
        run["all_processes_stopped"] = all(p.poll() is not None for p in processes)
        run["wall_seconds"] = time.perf_counter() - started
        for name in ["reference.json", "vectors.json"]:
            if (args.output / name).exists():
                run[name + "_sha256"] = digest(args.output / name)
        save(args.output / "run.json", run)
    return 0 if run["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
