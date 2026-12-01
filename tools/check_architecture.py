#!/usr/bin/env python3
"""Validate every production .NET project against visible Clean Architecture layers."""

import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
LAYERS = {"domain", "application", "infrastructure", "presentation", "bootstrap"}


def validate(root):
    root = root.resolve()
    source = root / "src"
    projects = sorted(
        p for p in source.rglob("*.csproj") if not {"bin", "obj", ".build"} & set(p.relative_to(source).parts)
    )
    identities = {}
    errors = []
    for project in projects:
        parts = project.relative_to(source).parts
        if len(parts) < 4 or parts[0] not in LAYERS:
            errors.append(f"{project.relative_to(root)}: project must be under layer/module/project")
            continue
        identities[project.resolve()] = (parts[0], parts[1])
    allowed = {
        "domain": {"domain"},
        "application": {"domain", "application"},
        "infrastructure": {"domain", "application", "infrastructure"},
        "presentation": {"domain", "application", "presentation"},
        "bootstrap": LAYERS,
    }
    graph = {}
    for project, (layer, module) in identities.items():
        graph[project] = []
        document = ET.parse(project)
        if layer in {"domain", "application"} and next(document.iter("PackageReference"), None) is not None:
            errors.append(f"{project.relative_to(root)}: inner layers cannot import external packages")
        if layer in {"domain", "application"} and next(document.iter("FrameworkReference"), None) is not None:
            errors.append(f"{project.relative_to(root)}: inner layers cannot import adapter frameworks")
        for reference in document.iter("ProjectReference"):
            target = (project.parent / reference.attrib["Include"]).resolve()
            if target not in identities:
                errors.append(f"{project.relative_to(root)}: unknown or non-production project reference")
                continue
            graph[project].append(target)
            target_layer, target_module = identities[target]
            if target_layer not in allowed[layer]:
                errors.append(f"{project.relative_to(root)}: forbidden {layer} → {target_layer} dependency")
            inbound_port = (
                layer == "presentation"
                and target_layer == "application"
                and target.stem.endswith(".Contracts")
            )
            if layer != "bootstrap" and target_module not in {module, "shared"} and not inbound_port:
                errors.append(
                    f"{project.relative_to(root)}: cross-module dependency requires a reviewed port"
                )
    visiting, visited = set(), set()

    def visit(project):
        if project in visiting:
            errors.append(f"{project.relative_to(root)}: dependency cycle")
            return
        if project in visited:
            return
        visiting.add(project)
        for target in graph.get(project, []):
            visit(target)
        visiting.remove(project)
        visited.add(project)

    for project in graph:
        visit(project)
    # A unit project cannot pull a real adapter transitively through a fixture library.
    for unit in (root / "tests/unit/backend").glob("*/*.csproj"):
        seen = set()

        def inspect_test(project):
            project = project.resolve()
            if project in seen:
                return
            seen.add(project)
            if not project.is_relative_to(root) or not project.is_file():
                errors.append(f"{unit.relative_to(root)}: invalid test dependency")
                return
            if project.is_relative_to(source):
                identity = identities.get(project)
                if identity is None or identity[0] not in {"domain", "application"}:
                    errors.append(f"{unit.relative_to(root)}: unit tests cannot depend on real adapters")
                    return
            elif not (
                project.is_relative_to(root / "tests/unit")
                or project.is_relative_to(root / "tests/support/backend")
            ):
                errors.append(f"{unit.relative_to(root)}: unit tests cannot depend on another test level")
                return
            document = ET.parse(project)
            if not project.is_relative_to(source):
                for package in document.iter("PackageReference"):
                    if package.attrib["Include"] not in {"xunit.v3", "coverlet.MTP"}:
                        errors.append(f"{unit.relative_to(root)}: unreviewed unit-test package")
            for reference in document.iter("ProjectReference"):
                inspect_test(project.parent / reference.attrib["Include"])

        inspect_test(unit)
    if not projects:
        errors.append("No production projects found")
    return errors, len(projects)


def main():
    errors, count = validate(ROOT)
    for error in errors:
        print(error, file=sys.stderr)
    if errors:
        return 1
    print(f"Architecture: {count} production projects, visible layers and dependency graph valid.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
