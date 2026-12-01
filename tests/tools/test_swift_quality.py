"""Regression fixtures for Swift test summary and per-module coverage gates."""

import sys
import tempfile
import unittest
from pathlib import Path

TOOLS = Path(__file__).resolve().parents[2] / "tools"
sys.path.insert(0, str(TOOLS))
import check_swift_coverage as COVERAGE
import test_swift as RUNNER


class SwiftQualityTests(unittest.TestCase):
    def test_only_nonempty_passing_run_without_skips_is_accepted(self):
        self.assertEqual(
            25, RUNNER.passed_count("✔ Test run with 25 tests in 7 suites passed after 0.1 seconds.")
        )
        for log in [
            "✔ Test run with 0 tests in 1 suite passed",
            "✔ Test run with 7 tests in 2 suites passed\n↷ Test foo skipped",
            "✘ failed\n✔ Test run with 7 tests in 2 suites passed",
            "Build complete!",
        ]:
            with self.assertRaises(ValueError):
                RUNNER.passed_count(log)

    def test_missing_source_or_weak_module_cannot_hide_in_total(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            directory = root / "src/application/macos/App/Sources/Client"
            directory.mkdir(parents=True)
            (directory / "Rules.swift").write_text("func rule() -> Bool { true }")
            expected = {"Client": {"layer": "application", "package": "App", "declarations_only": {}}}
            report = {
                "data": [
                    {
                        "files": [
                            {
                                "filename": str(directory / "Rules.swift"),
                                "summary": {"lines": {"count": 10, "covered": 1}},
                            }
                        ]
                    }
                ]
            }
            self.assertEqual({"Client": (1, 10)}, COVERAGE.measure(report, expected, root))
            (directory / "NewRules.swift").write_text("func newRule() -> Bool { false }")
            with self.assertRaisesRegex(ValueError, "missing source"):
                COVERAGE.measure(report, expected, root)
