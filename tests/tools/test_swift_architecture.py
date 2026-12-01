"""Negative architecture fixtures for the local Swift package graph."""

import importlib.util
import tempfile
import unittest
from pathlib import Path

SPEC = importlib.util.spec_from_file_location(
    "swift_architecture", Path(__file__).resolve().parents[2] / "tools/check_swift_architecture.py"
)
ARCH = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(ARCH)


class SwiftArchitectureTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)

    def package(self, layer, name, dependency=None, source="import Foundation\n"):
        directory = self.root / f"src/{layer}/macos/{name}"
        sources = directory / f"Sources/{name}"
        sources.mkdir(parents=True)
        (sources / "Value.swift").write_text(source)
        deps = f'.package(name: "Other", path: "{dependency}")' if dependency else ""
        (directory / "Package.swift").write_text(
            f'let p = Package(dependencies: [{deps}], targets: [.target(name: "{name}")])'
        )
        return directory

    def test_valid_local_layers(self):
        self.package("domain", "Domain")
        self.package("application", "Application", "../../../domain/macos/Domain")
        self.assertEqual(([], 2, 2), ARCH.validate(self.root))

    def test_outer_dependency_even_when_unused_is_rejected(self):
        self.package("infrastructure", "Adapter")
        self.package("application", "Application", "../../../infrastructure/macos/Adapter")
        self.assertTrue(any("forbidden application" in x for x in ARCH.validate(self.root)[0]))

    def test_inner_system_io_and_ui_import_are_rejected(self):
        self.package("domain", "Domain", source="import SwiftUI\nlet x = FileManager.default\n")
        errors = ARCH.validate(self.root)[0]
        self.assertTrue(any("adapter framework" in x for x in errors))
        self.assertTrue(any("system I/O" in x for x in errors))

    def test_external_or_unknown_packages_are_not_silently_accepted(self):
        directory = self.package("domain", "Domain")
        (directory / "Package.swift").write_text(
            'let p = Package(dependencies: [.package(url: "https://invalid", from: "1.0")])'
        )
        self.assertTrue(any("local package" in x for x in ARCH.validate(self.root)[0]))
        (directory / "Package.swift").write_text(
            'let p = Package(dependencies: [.package(name: "Missing", path: "../Missing")])'
        )
        self.assertTrue(any("unknown Swift" in x for x in ARCH.validate(self.root)[0]))

    def test_unit_harness_cannot_pull_adapter_transitively(self):
        self.package("infrastructure", "Adapter")
        unit = self.root / "tests/unit/macos"
        unit.mkdir(parents=True)
        (unit / "Package.swift").write_text(
            'let p = Package(dependencies: [.package(name: "Adapter", path: "../../../src/infrastructure/macos/Adapter")])'
        )
        self.assertTrue(any("real adapters" in x for x in ARCH.validate(self.root)[0]))

    def test_cycles_and_out_of_layer_packages_are_rejected(self):
        self.package("domain", "First", "../Second")
        self.package("domain", "Second", "../First")
        self.assertTrue(any("cycle" in x for x in ARCH.validate(self.root)[0]))
        hidden = self.root / "src/legacy/Package.swift"
        hidden.parent.mkdir(parents=True)
        hidden.write_text("let p = Package()")
        self.assertTrue(any("must be under" in x for x in ARCH.validate(self.root)[0]))
