#!/usr/bin/env python3
"""Enforce per-module Swift coverage; never merge unit and integration reports."""

import argparse
import hashlib
import json
from pathlib import Path

from test_swift import source_digest

ROOT = Path(__file__).resolve().parents[1]


def measure(report, expected, source_root):
    files = [file for data in report["data"] for file in data["files"]]
    results = {}
    for module, definition in expected.items():
        relative = f"src/{definition['layer']}/macos/{definition['package']}/Sources/{module}"
        sources = {p.name for p in (source_root / relative).glob("*.swift")}
        exemptions = definition["declarations_only"]
        if (
            not sources
            or not set(exemptions).issubset(sources)
            or any(not reason for reason in exemptions.values())
        ):
            raise ValueError(f"{module}: missing sources or invalid declarations-only review")
        selected = {}
        for file in files:
            normalized = file["filename"].replace("\\", "/")
            marker = "/" + relative + "/"
            if marker not in normalized:
                continue
            name = normalized.split(marker, 1)[1]
            if name not in sources or name in selected:
                raise ValueError(f"{module}: unexpected or duplicate source in coverage")
            selected[name] = file["summary"]["lines"]
        missing = sources - set(selected) - set(exemptions)
        if missing:
            raise ValueError(f"{module}: uncovered/missing source report: {sorted(missing)}")
        count = sum(item["count"] for item in selected.values())
        covered = sum(item["covered"] for item in selected.values())
        if count <= 0 or covered < 0 or covered > count:
            raise ValueError(f"{module}: invalid or empty executable coverage")
        results[module] = (covered, count)
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("level", choices=["unit", "integration"])
    parser.add_argument("directory", type=Path)
    parser.add_argument("--baseline", action="store_true", help="Measure only; not a CI gate")
    args = parser.parse_args()
    manifest = json.loads((args.directory / "run.json").read_text())
    report = args.directory / "coverage.json"
    if (
        manifest["format"] != 1
        or manifest["level"] != args.level
        or manifest["tests"] < 1
        or manifest["skipped"] != 0
    ):
        raise ValueError("Wrong test level, invalid run, or skipped cases")
    if (
        manifest["source_sha256"] != source_digest()
        or manifest["report_sha256"] != hashlib.sha256(report.read_bytes()).hexdigest()
    ):
        raise ValueError("Stale source or modified coverage report")
    policy = json.loads((ROOT / "configs/testing/coverage.json").read_text())
    results = measure(json.loads(report.read_text()), policy["swift"][args.level], ROOT)
    passed = True
    for module, (covered, count) in results.items():
        percent = 100 * covered / count
        threshold = policy[args.level]["line_percent"]
        print(f"{args.level} {module}: {covered}/{count} = {percent:.2f}% (required {threshold}%)")
        passed &= percent >= threshold
    return 0 if passed or args.baseline else 1


if __name__ == "__main__":
    raise SystemExit(main())
