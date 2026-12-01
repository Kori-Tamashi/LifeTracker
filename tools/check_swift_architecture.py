#!/usr/bin/env python3
"""Check constrained local Swift manifests and imports without executing arbitrary Swift."""

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
LAYERS = {"domain", "application", "infrastructure", "presentation", "bootstrap"}
ALLOWED = {
    "domain": {"domain"},
    "application": {"domain", "application"},
    "infrastructure": {"domain", "application", "infrastructure"},
    "presentation": {"domain", "application", "presentation"},
    "bootstrap": LAYERS,
}
IMPORT = re.compile(r"^\s*(?:@testable\s+)?import\s+(\w+)", re.MULTILINE)
PACKAGE = re.compile(r'\.package\(\s*name:\s*"([^"]+)",\s*path:\s*"([^"]+)"\s*\)')
TARGET = re.compile(r'\.(?:executableTarget|target|testTarget)\(\s*name:\s*"([^"]+)"')
BANNED_INNER = {"AppKit", "SwiftUI", "Observation", "Darwin", "FoundationNetworking", "Network", "SQLite3"}
# Foundation contains transport and I/O as well as pure values; these symbols belong in adapters.
IO = re.compile(
    r"\b(?:FileManager|FileHandle|URLSession|URLRequest|HTTPURLResponse|Process|UserDefaults|NSOpenPanel|NSAlert)\b|\bData\(contentsOf:|\.write\(to:"
)


def validate(root):
    root = root.resolve()
    manifests = sorted(p for p in (root / "src").rglob("Package.swift") if ".build" not in p.parts)
    packages, modules, errors = {}, {}, []
    for manifest in manifests:
        parts = manifest.relative_to(root / "src").parts
        if len(parts) != 4 or parts[0] not in LAYERS or parts[1] != "macos":
            errors.append(f"{manifest.relative_to(root)}: Swift package must be under layer/macos/package")
            continue
        text = manifest.read_text()
        packages[manifest.parent.resolve()] = (parts[0], text)
        for name in TARGET.findall(text):
            if name in modules:
                errors.append(f"{manifest.relative_to(root)}: duplicate Swift module {name}")
            modules[name] = parts[0]
        if text.count(".package(") != len(PACKAGE.findall(text)):
            errors.append(
                f"{manifest.relative_to(root)}: only explicit named local package dependencies are allowed"
            )
    graph = {}
    for directory, (layer, text) in packages.items():
        graph[directory] = []
        for _, path in PACKAGE.findall(text):
            target = (directory / path).resolve()
            if target not in packages:
                errors.append(f"{directory.relative_to(root)}: unknown Swift dependency")
                continue
            graph[directory].append(target)
            if packages[target][0] not in ALLOWED[layer]:
                errors.append(
                    f"{directory.relative_to(root)}: forbidden {layer} → {packages[target][0]} dependency"
                )
        for source in (directory / "Sources").rglob("*.swift"):
            value = source.read_text()
            for name in IMPORT.findall(value):
                if name in modules and modules[name] not in ALLOWED[layer]:
                    errors.append(f"{source.relative_to(root)}: forbidden {layer} import {name}")
                if layer in {"domain", "application"} and name in BANNED_INNER:
                    errors.append(f"{source.relative_to(root)}: adapter framework in inner layer")
            if layer in {"domain", "application"} and IO.search(value):
                errors.append(f"{source.relative_to(root)}: system I/O in inner layer")
    visiting, visited = set(), set()

    def visit(package):
        if package in visiting:
            errors.append("Swift package dependency cycle")
            return
        if package in visited:
            return
        visiting.add(package)
        for target in graph.get(package, []):
            visit(target)
        visiting.remove(package)
        visited.add(package)

    for package in graph:
        visit(package)
    # The unit harness may include view models, but cannot import/reach real adapters.
    for manifest in (root / "tests/unit/macos").glob("Package.swift"):

        def inspect(directory, seen):
            if directory in seen:
                return
            seen.add(directory)
            if directory in packages:
                if packages[directory][0] in {"infrastructure", "bootstrap"}:
                    errors.append("Swift unit harness cannot depend on real adapters")
                    return
                text = packages[directory][1]
            else:
                text = (directory / "Package.swift").read_text()
            for _, path in PACKAGE.findall(text):
                target = (directory / path).resolve()
                if target not in packages:
                    errors.append("Swift unit harness has unknown dependency")
                else:
                    inspect(target, seen)

        inspect(manifest.parent.resolve(), set())
        for source in (manifest.parent / "Tests").rglob("*.swift"):
            value = source.read_text()
            if IO.search(value):
                errors.append(f"{source.relative_to(root)}: system I/O in unit test")
            for name in IMPORT.findall(value):
                if modules.get(name) in {"infrastructure", "bootstrap"}:
                    errors.append(f"{source.relative_to(root)}: real adapter imported by unit test")
    if not manifests:
        errors.append("No Swift production packages found")
    return errors, len(manifests), len(modules)


def main():
    errors, packages, modules = validate(ROOT)
    for error in errors:
        print(error, file=sys.stderr)
    if errors:
        return 1
    print(f"Swift architecture: {packages} packages, {modules} modules, layer dependencies valid.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
