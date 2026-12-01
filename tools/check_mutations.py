#!/usr/bin/env python3
"""Exercise a reviewed set of critical mutants in an isolated synthetic source copy."""

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import tempfile
import time
import uuid
from pathlib import Path

from test_backend import test_count

ROOT = Path(__file__).resolve().parents[1]


def test_command(root, project):
    binary = f"tests/unit/backend/{project}/bin/Debug/net10.0/{project}.dll"
    if not (root / binary).is_file():
        raise ValueError("Mutation must target a built unit project")
    return [
        "dotnet",
        "test",
        "--root-directory",
        str(root),
        "--test-modules",
        binary,
        "--minimum-expected-tests",
        "1",
        "--no-ansi",
    ]


def classify(completed):
    # A compiler failure, runner crash or empty run must never be credited as a killed mutant.
    failed = re.search(r"^\s*failed:\s*(\d+)\s*$", completed.stdout, re.M | re.I)
    total = re.search(r"^\s*total:\s*(\d+)\s*$", completed.stdout, re.M | re.I)
    skipped = re.search(r"^\s*skipped:\s*(\d+)\s*$", completed.stdout, re.M | re.I)
    if not failed or not total or not skipped or int(total[1]) < 1 or int(skipped[1]):
        return "invalid"
    if completed.returncode and int(failed[1]) > 0:
        return "killed"
    if completed.returncode == 0 and int(failed[1]) == 0:
        test_count(completed.stdout)
        return "survived"
    return "invalid"


def validate_mutation(root, entry):
    root = root.resolve()
    path = root / entry["source"]
    if not path.resolve().is_relative_to(root / "src") or not path.is_file():
        raise ValueError("Mutation source escapes product source")
    original = path.read_text()
    if original.count(entry["before"]) != 1 or entry["before"] == entry["after"]:
        raise ValueError("Mutation no longer matches exactly one reviewed expression")
    if not (root / "tests/unit/backend" / entry["tests"] / (entry["tests"] + ".csproj")).is_file():
        raise ValueError("Mutation must target an existing unit-test project")
    return path, original


def run(output):
    if output.exists():
        raise ValueError("Use a fresh mutation results directory")
    output.mkdir(parents=True)
    config = json.loads((ROOT / "configs/testing/critical-mutations.json").read_text())
    entries = config["mutations"]
    if config.get("format") != 1 or not entries or len({m["name"] for m in entries}) != len(entries):
        raise ValueError("Invalid mutation set")
    tracked = [
        Path(p.decode())
        for p in subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).split(b"\0")
        if p
    ]
    selected = [
        p
        for p in tracked
        if p.parts[0] in {"src", "tests", "configs"}
        or p in {Path("tools/dotnet.sh"), Path("docs/architecture/storage/schema-v1.sql")}
    ]
    fingerprint = hashlib.sha256()
    for path in sorted(selected):
        fingerprint.update(path.as_posix().encode() + b"\0")
        fingerprint.update(hashlib.sha256((ROOT / path).read_bytes()).digest())
    results = []
    with tempfile.TemporaryDirectory(prefix="lifetracker-mutants-synthetic-") as temporary:
        root = Path(temporary).resolve()
        for path in selected:
            source, target = ROOT / path, root / path
            target.parent.mkdir(parents=True, exist_ok=True)
            if source.is_symlink():
                target.symlink_to(source.readlink())
            else:
                shutil.copy2(source, target)
        import os

        environment = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US")

        def command(arguments, name):
            result = subprocess.run(
                arguments,
                cwd=root / "configs/dotnet",
                env=environment,
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                timeout=180,
            )
            (output / (name + ".log")).write_text(result.stdout)
            return result

        restore = command(["sh", str(root / "tools/dotnet.sh"), "restore", "--locked-mode"], "restore")
        if restore.returncode:
            raise ValueError("Mutation baseline restore failed")
        build = [
            "sh",
            str(root / "tools/dotnet.sh"),
            "build",
            "--no-restore",
            "-m:1",
            "-nr:false",
            "-p:UseSharedCompilation=false",
        ]
        if command(build, "baseline-build").returncode:
            raise ValueError("Mutation baseline build failed")
        for project in sorted({m["tests"] for m in entries}):
            baseline = command(test_command(root, project), "baseline-" + project)
            if baseline.returncode:
                raise ValueError("Original unit tests must pass before mutation")
            test_count(baseline.stdout)
        for mutation in entries:
            path, original = validate_mutation(root, mutation)
            started = time.monotonic()
            try:
                path.write_text(original.replace(mutation["before"], mutation["after"]))
                built = command(build, mutation["name"] + "-build")
                status = "invalid"
                if built.returncode == 0:
                    status = classify(
                        command(test_command(root, mutation["tests"]), mutation["name"] + "-tests")
                    )
                results.append(
                    {
                        "name": mutation["name"],
                        "status": status,
                        "seconds": round(time.monotonic() - started, 3),
                    }
                )
                print(mutation["name"] + ": " + status, flush=True)
            finally:
                path.write_text(original)
        # The working checkout was never edited; only the disposable copy contains instrumented outputs.
    (output / "mutations.json").write_text(
        json.dumps(
            {
                "format": 1,
                "source_fingerprint": fingerprint.hexdigest(),
                "scope": "reviewed critical expressions, not whole-project mutation coverage",
                "results": results,
            },
            indent=2,
        )
        + "\n"
    )
    if any(r["status"] != "killed" for r in results):
        raise ValueError("Critical mutation survived or was invalid")
    print(f"Critical mutations: {len(results)}/{len(entries)} killed.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    output = (args.output or ROOT / "var/quality" / ("mutations-" + uuid.uuid4().hex[:10])).resolve()
    run(output)


if __name__ == "__main__":
    main()
