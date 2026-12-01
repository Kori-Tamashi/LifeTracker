#!/usr/bin/env python3
"""Check independent per-module Cobertura coverage, refusing absent projects or assemblies."""

import argparse
import json
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def combine(reports, layers):
    lines, assemblies = {}, set()
    for report in reports:
        document = ET.parse(report)
        if document.getroot().tag != "coverage":
            raise ValueError("Expected Cobertura document")
        for package in document.findall("./packages/package"):
            assemblies.add(package.attrib["name"])
            for source in package.findall("./classes/class"):
                path = Path(source.attrib["filename"].replace("\\", "/"))
                parts = path.parts
                if parts and parts[0] == "src":
                    parts = parts[1:]
                if len(parts) < 4 or parts[0] not in layers:
                    continue
                if ".." in parts:
                    raise ValueError("Coverage path escapes source tree")
                key = "/".join(parts)
                for line in source.findall("./lines/line"):
                    number, hits = int(line.attrib["number"]), int(line.attrib["hits"])
                    if number < 1 or hits < 0:
                        raise ValueError("Invalid coverage line")
                    identity = (key, number)
                    lines[identity] = lines.get(identity, False) or hits > 0
    modules = {}
    for (path, number), covered in lines.items():
        module = Path(path).parts[1]
        stats = modules.setdefault(module, {"covered": 0, "coverable": 0})
        stats["coverable"] += 1
        stats["covered"] += int(covered)
    return modules, assemblies


def evaluate(root, directory, level):
    root, directory = root.resolve(), directory.resolve()
    policy = json.loads((root / "configs/testing/coverage.json").read_text())[level]
    manifest = json.loads((directory / "run.json").read_text())
    expected = {
        p.relative_to(root).as_posix() for p in (root / "tests" / level / "backend").glob("*/*.csproj")
    }
    records = manifest["projects"]
    if (
        manifest.get("format") != 1
        or manifest.get("level") != level
        or {p["project"] for p in records} != expected
        or len(records) != len(expected)
    ):
        raise ValueError("Coverage run does not contain every test project for this level")
    reports = []
    for record in records:
        if record["tests"] < 1 or not record["coverage"]:
            raise ValueError("Empty test execution or missing coverage")
        for relative in record["coverage"]:
            report = directory / relative
            if not report.resolve().is_relative_to(directory) or not report.is_file():
                raise ValueError("Missing or escaping coverage report")
            reports.append(report)
    modules, assemblies = combine(reports, set(policy["layers"]))
    production = [p for layer in policy["layers"] for p in (root / "src" / layer).glob("*/*/*.csproj")]
    missing = {p.stem for p in production} - assemblies
    if missing:
        raise ValueError("Production assemblies missing from coverage: " + ", ".join(sorted(missing)))
    if not modules:
        raise ValueError("No product lines found in coverage reports")
    for module, stats in modules.items():
        stats["percent"] = round(100 * stats["covered"] / stats["coverable"], 2)
        stats["threshold"] = policy["line_percent"]
        stats["passed"] = stats["covered"] * 100 >= stats["coverable"] * policy["line_percent"]
    return modules


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("level", choices=["unit", "integration"])
    parser.add_argument("directory", type=Path)
    parser.add_argument(
        "--baseline", action="store_true", help="Measure before strengthening tests; does not qualify CI"
    )
    args = parser.parse_args()
    modules = evaluate(ROOT, args.directory, args.level)
    print(json.dumps({"level": args.level, "baseline_only": args.baseline, "modules": modules}, indent=2))
    if not args.baseline and not all(row["passed"] for row in modules.values()):
        raise SystemExit("Coverage threshold failed")


if __name__ == "__main__":
    main()
