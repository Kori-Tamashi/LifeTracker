"""Negative fixtures prove layer checks cannot silently omit a new project."""

import importlib.util
import tempfile
import unittest
from pathlib import Path

SPEC = importlib.util.spec_from_file_location(
    "architecture", Path(__file__).resolve().parents[2] / "tools/check_architecture.py"
)
ARCH = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(ARCH)


class ArchitectureLayoutTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)

    def project(self, name, reference=None):
        path = self.root / "src" / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(
            "<Project>"
            + (f'<ItemGroup><ProjectReference Include="{reference}" /></ItemGroup>' if reference else "")
            + "</Project>"
        )
        return path

    def test_valid_application_domain_port(self):
        self.project("domain/state/Domain/Domain.csproj")
        self.project(
            "application/state/Application/Application.csproj", "../../../domain/state/Domain/Domain.csproj"
        )
        self.assertEqual(([], 2), ARCH.validate(self.root))

    def test_domain_cannot_reference_outer_layer(self):
        self.project("infrastructure/state/Adapter/Adapter.csproj")
        self.project(
            "domain/state/Domain/Domain.csproj", "../../../infrastructure/state/Adapter/Adapter.csproj"
        )
        self.assertTrue(any("forbidden domain" in error for error in ARCH.validate(self.root)[0]))

    def test_new_project_outside_layers_is_not_silently_ignored(self):
        self.project("legacy/Hidden.csproj")
        self.assertTrue(any("project must be under" in error for error in ARCH.validate(self.root)[0]))

    def test_cycle_and_unknown_reference_are_rejected(self):
        self.project("domain/state/First/First.csproj", "../Second/Second.csproj")
        self.project("domain/state/Second/Second.csproj", "../First/First.csproj")
        self.assertTrue(any("cycle" in error for error in ARCH.validate(self.root)[0]))
        self.project("domain/state/First/First.csproj", "../Missing/Missing.csproj")
        self.assertTrue(any("unknown" in error for error in ARCH.validate(self.root)[0]))

    def test_cross_module_dependency_requires_port(self):
        self.project("domain/journal/Journal/Journal.csproj")
        self.project("domain/state/State/State.csproj", "../../journal/Journal/Journal.csproj")
        self.assertTrue(any("cross-module" in error for error in ARCH.validate(self.root)[0]))

    def test_unused_external_package_is_rejected_in_inner_layer(self):
        project = self.project("domain/state/Domain/Domain.csproj")
        project.write_text(
            '<Project><ItemGroup><PackageReference Include="Microsoft.EntityFrameworkCore" /></ItemGroup></Project>'
        )
        self.assertTrue(any("external packages" in error for error in ARCH.validate(self.root)[0]))

    def test_unit_project_cannot_smuggle_sqlite_through_shared_fixture(self):
        self.project("infrastructure/state/Adapter/Adapter.csproj")
        support = self.root / "tests/support/backend/Fixtures/Fixtures.csproj"
        support.parent.mkdir(parents=True)
        support.write_text(
            '<Project><ItemGroup><ProjectReference Include="../../../../src/infrastructure/state/Adapter/Adapter.csproj" /></ItemGroup></Project>'
        )
        unit = self.root / "tests/unit/backend/Unit/Unit.csproj"
        unit.parent.mkdir(parents=True)
        unit.write_text(
            '<Project><ItemGroup><ProjectReference Include="../../../support/backend/Fixtures/Fixtures.csproj" /></ItemGroup></Project>'
        )
        self.assertTrue(any("real adapters" in error for error in ARCH.validate(self.root)[0]))

    def test_unit_fixture_cannot_import_sqlite_package_directly(self):
        self.project("domain/state/Domain/Domain.csproj")
        support = self.root / "tests/support/backend/Fixtures/Fixtures.csproj"
        support.parent.mkdir(parents=True)
        support.write_text(
            '<Project><ItemGroup><PackageReference Include="Microsoft.Data.Sqlite" /></ItemGroup></Project>'
        )
        unit = self.root / "tests/unit/backend/Unit/Unit.csproj"
        unit.parent.mkdir(parents=True)
        unit.write_text(
            '<Project><ItemGroup><ProjectReference Include="../../../support/backend/Fixtures/Fixtures.csproj" /></ItemGroup></Project>'
        )
        self.assertTrue(any("unreviewed unit-test package" in error for error in ARCH.validate(self.root)[0]))
