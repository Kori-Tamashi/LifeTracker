#!/usr/bin/env python3
"""Run one Swift test level, reject skips, and preserve fresh coverage provenance."""

import argparse
import hashlib
import json
import re
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def source_digest(root=ROOT):
    paths = sorted(
        p
        for base in ["src", "tests/unit/macos", "tests/integration/macos"]
        for p in (root / base).rglob("*.swift")
        if ".build" not in p.parts
    )
    digest = hashlib.sha256()
    for path in paths:
        digest.update(path.relative_to(root).as_posix().encode())
        digest.update(path.read_bytes())
    return digest.hexdigest()


def passed_count(log):
    summaries = re.findall(r"✔ Test run with (\d+) tests? in \d+ suites? passed", log)
    if (
        len(summaries) != 1
        or int(summaries[0]) < 1
        or re.search(r"\b(?:skipped|disabled)\b|✘", log, re.IGNORECASE)
    ):
        raise ValueError("Swift run must pass with nonzero tests and zero skips")
    return int(summaries[0])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("level", choices=["unit", "integration"])
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--host", type=Path)
    parser.add_argument("--skip-build", action="store_true")
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    before = source_digest()
    package = ROOT / f"tests/{args.level}/macos"
    report = Path(
        subprocess.check_output(
            ["sh", "tools/test_macos.sh", args.level, "--show-codecov-path"], cwd=ROOT, text=True
        ).strip()
    ).resolve()
    if (
        not report.is_relative_to((package / ".build").resolve())
        or report.parent.name != "codecov"
        or report.suffix != ".json"
    ):
        raise ValueError("SwiftPM coverage export must be inside this package's codecov directory")
    # SwiftPM merges profraw files; clearing only this generated directory prevents stale coverage.
    if report.parent.exists():
        shutil.rmtree(report.parent)
    options = ["--enable-code-coverage"] + (["--skip-build"] if args.skip_build else [])
    if args.level == "integration":
        if not args.host or not args.host.is_file():
            parser.error("integration requires an existing --host DLL; live cases must never skip")
        command = [sys.executable, "tools/smoke_macos_client.py", str(args.host.resolve()), *options]
    else:
        command = ["sh", "tools/test_macos.sh", "unit", *options]
    result = subprocess.run(
        command, cwd=ROOT, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=300
    )
    (output / "tests.log").write_text(result.stdout)
    print(result.stdout, end="")
    if result.returncode:
        return result.returncode
    total = passed_count(result.stdout)
    if source_digest() != before:
        raise ValueError("Swift sources changed during the test run")
    if not report.is_file():
        raise ValueError(f"SwiftPM did not produce a fresh coverage export: {report}")
    shutil.copyfile(report, output / "coverage.json")
    manifest = {
        "format": 1,
        "level": args.level,
        "tests": total,
        "skipped": 0,
        "source_sha256": before,
        "report_sha256": hashlib.sha256((output / "coverage.json").read_bytes()).hexdigest(),
    }
    (output / "run.json").write_text(json.dumps(manifest, indent=2) + "\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
