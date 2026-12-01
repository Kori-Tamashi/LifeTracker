#!/usr/bin/env python3
"""Run one test-pyramid level from built DLLs; never restore or compile."""

import argparse
import hashlib
import json
import os
import re
import subprocess
import time
import uuid
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def hashes(directory):
    return {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in directory.glob("LifeTracker*.dll")}


def test_count(output):
    counts = {}
    for name in ["total", "failed", "succeeded", "skipped"]:
        match = re.search(r"^\s*" + name + r":\s*(\d+)\s*$", output, re.M | re.I)
        if not match:
            raise ValueError("Incomplete test summary")
        counts[name] = int(match[1])
    if counts["total"] < 1 or counts["failed"] or counts["skipped"] or counts["succeeded"] != counts["total"]:
        raise ValueError("Failed, skipped or empty test execution")
    return counts["total"]


def run_level(level, configuration, output, coverage):
    projects = sorted((ROOT / "tests" / level / "backend").glob("*/*.csproj"))
    if not projects:
        raise ValueError("No test projects found for selected level")
    if output.exists():
        raise ValueError("Use a new results directory; stale reports are never reused")
    output.mkdir(parents=True)
    results = []
    for project in projects:
        binary = project.parent / "bin" / configuration / "net10.0" / (project.stem + ".dll")
        if not binary.is_file():
            raise ValueError(f"Missing built test module: {binary.relative_to(ROOT)}")
        report_root = output / project.stem
        command = [
            "dotnet",
            "test",
            "--root-directory",
            str(ROOT),
            "--test-modules",
            binary.relative_to(ROOT).as_posix(),
            "--minimum-expected-tests",
            "1",
            "--no-ansi",
            "--results-directory",
            str(report_root),
        ]
        if coverage:
            command += [
                "--coverlet",
                "--coverlet-include",
                "[LifeTracker.*]*",
                "--coverlet-exclude",
                "[*.Tests]*",
                "--coverlet-exclude",
                "[LifeTracker.Testing]*",
                "--coverlet-output-format",
                "cobertura",
            ]
        environment = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US")
        before = hashes(binary.parent)
        started = time.monotonic()
        completed = subprocess.run(
            command,
            cwd=ROOT / "configs/dotnet",
            env=environment,
            stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT,
            text=True,
            timeout=180,
        )
        print(completed.stdout, end="", flush=True)
        report_root.mkdir(parents=True, exist_ok=True)
        (report_root / "test.log").write_text(completed.stdout)
        if hashes(binary.parent) != before:
            raise ValueError("Test instrumentation did not restore the tested binaries")
        if completed.returncode:
            raise ValueError(f"{project.stem}: test runner exited {completed.returncode}")
        total = test_count(completed.stdout)
        reports = sorted(report_root.glob("*.xml"))
        if coverage and not reports:
            raise ValueError("Coverage report missing despite successful test runner")
        results.append(
            {
                "project": project.relative_to(ROOT).as_posix(),
                "tests": total,
                "seconds": round(time.monotonic() - started, 3),
                "binary_sha256": before,
                "coverage": [p.relative_to(output).as_posix() for p in reports],
            }
        )
    (output / "run.json").write_text(
        json.dumps(
            {"format": 1, "level": level, "configuration": configuration, "projects": results}, indent=2
        )
        + "\n"
    )
    print(f"{level}: {sum(p['tests'] for p in results)} passed; reports: {output}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("level", choices=["unit", "integration", "architecture"])
    parser.add_argument("--configuration", choices=["Debug", "Release"], default="Debug")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--coverage", action="store_true")
    args = parser.parse_args()
    if args.coverage and args.level == "architecture":
        parser.error("Architecture checks do not contribute product coverage")
    destination = (args.output or ROOT / "var/quality" / (args.level + "-" + uuid.uuid4().hex[:10])).resolve()
    run_level(args.level, args.configuration, destination, args.coverage)


if __name__ == "__main__":
    main()
