"""Negative coverage fixtures: per-module thresholds and complete independent runs."""

import importlib.util
import json
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path
from unittest.mock import patch


def load(name):
    spec = importlib.util.spec_from_file_location(
        name, Path(__file__).resolve().parents[2] / ("tools/" + name + ".py")
    )
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


COVERAGE, RUNNER = load("check_coverage"), load("test_backend")


class CoverageGateTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.reports = self.root / "reports"
        self.reports.mkdir()
        config = self.root / "configs/testing/coverage.json"
        config.parent.mkdir(parents=True)
        config.write_text(json.dumps({"unit": {"line_percent": 90, "layers": ["domain", "application"]}}))
        self.records = []

    def report(self, module, hits, filename="coverage.xml"):
        project = self.root / f"src/domain/{module}/{module.title()}/{module.title()}.csproj"
        project.parent.mkdir(parents=True, exist_ok=True)
        project.write_text("<Project />")
        test = self.root / f"tests/unit/backend/{filename}/{filename}.csproj"
        test.parent.mkdir(parents=True, exist_ok=True)
        test.write_text("<Project />")
        document = ET.Element("coverage")
        package = ET.SubElement(ET.SubElement(document, "packages"), "package", name=module.title())
        source = ET.SubElement(
            ET.SubElement(package, "classes"), "class", filename=f"domain/{module}/{module.title()}/Rules.cs"
        )
        lines = ET.SubElement(source, "lines")
        for number, hit in enumerate(hits, 1):
            ET.SubElement(lines, "line", number=str(number), hits=str(hit))
        ET.ElementTree(document).write(self.reports / filename)
        self.records.append(
            {"project": test.relative_to(self.root).as_posix(), "tests": 1, "coverage": [filename]}
        )
        self.manifest()

    def manifest(self, level="unit"):
        (self.reports / "run.json").write_text(
            json.dumps({"format": 1, "level": level, "projects": self.records})
        )

    def test_well_covered_module_cannot_hide_another_modules_gap(self):
        self.report("state", [1] * 8 + [0] * 2, "state.xml")
        self.report("journal", [1] * 100, "journal.xml")
        result = COVERAGE.evaluate(self.root, self.reports, "unit")
        self.assertFalse(result["state"]["passed"])
        self.assertTrue(result["journal"]["passed"])

    def test_same_line_is_counted_once_and_hits_are_unioned_only_within_level(self):
        self.report("state", [1, 0], "first.xml")
        self.report("state", [0, 1], "second.xml")
        result = COVERAGE.evaluate(self.root, self.reports, "unit")["state"]
        self.assertEqual((2, 2, 100), (result["covered"], result["coverable"], result["percent"]))
        self.manifest("integration")
        with self.assertRaises(ValueError):
            COVERAGE.evaluate(self.root, self.reports, "unit")

    def test_missing_production_assembly_cannot_disappear_from_denominator(self):
        self.report("state", [1])
        project = self.root / "src/application/state/Unmeasured/Unmeasured.csproj"
        project.parent.mkdir(parents=True)
        project.write_text("<Project />")
        with self.assertRaisesRegex(ValueError, "assemblies missing"):
            COVERAGE.evaluate(self.root, self.reports, "unit")

    def test_absent_test_project_or_report_refuses_qualification(self):
        self.report("state", [1])
        self.records.clear()
        self.manifest()
        with self.assertRaises(ValueError):
            COVERAGE.evaluate(self.root, self.reports, "unit")

    def test_test_summary_requires_zero_skips_failures_and_nonempty_run(self):
        summary = "total: 4\nfailed: 0\nsucceeded: 4\nskipped: 0\n"
        self.assertEqual(4, RUNNER.test_count(summary))
        for invalid in [
            summary.replace("skipped: 0", "skipped: 1"),
            summary.replace("failed: 0", "failed: 1"),
            summary.replace("total: 4", "total: 0"),
            summary.replace("succeeded: 4\n", ""),
        ]:
            with self.assertRaises(ValueError):
                RUNNER.test_count(invalid)


class CriticalMutationTests(unittest.TestCase):
    def test_compilation_errors_and_runner_crashes_are_not_killed_mutants(self):
        with patch.dict(sys.modules, {"test_backend": RUNNER}):
            mutations = load("check_mutations")
        passing = "total: 4\nfailed: 0\nsucceeded: 4\nskipped: 0\n"
        failing = "total: 4\nfailed: 1\nsucceeded: 3\nskipped: 0\n"
        self.assertEqual("survived", mutations.classify(subprocess.CompletedProcess([], 0, passing)))
        self.assertEqual("killed", mutations.classify(subprocess.CompletedProcess([], 2, failing)))
        self.assertEqual("invalid", mutations.classify(subprocess.CompletedProcess([], 1, "compiler failed")))
        self.assertEqual("invalid", mutations.classify(subprocess.CompletedProcess([], 1, passing)))
        self.assertEqual(
            "invalid",
            mutations.classify(
                subprocess.CompletedProcess([], 2, failing.replace("skipped: 0", "skipped: 1"))
            ),
        )
