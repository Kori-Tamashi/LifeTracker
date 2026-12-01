"""Release gate regressions: evidence cannot promote skipped/failed tests or branch builds."""

import hashlib
import importlib.util
import io
import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location(
    "beta_release", Path(__file__).resolve().parents[2] / "tools/beta_release.py"
)
BETA = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(BETA)


class BetaEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.acceptance = {
            "format": 1,
            "version": BETA.config()["version"],
            "cases": {k: "pass" for k in BETA.MANUAL_CASES},
        }
        guard = patch.object(BETA, "manual_acceptance", return_value=self.acceptance)
        guard.start()
        self.addCleanup(guard.stop)
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.logs = self.root / "logs"
        self.logs.mkdir()
        self.write("tooling", "Ran 37 tests in 0.5s\n\nOK\n")
        self.write("dotnet", "Test run summary: Passed!\n  total: 121\n  failed: 0\n  succeeded: 121\n")
        self.write(
            "swift",
            "\x1b[32m✔\x1b[0m Test sample() passed after 0.1 seconds.\n➜ Test live() skipped.\n✔ Suite Example passed after 1s.\n✔ Test run with 2 tests passed after 1s.\n",
        )
        self.integration = (
            "".join(
                "✔ Test " + name + "() passed after 1s.\n"
                for name in [
                    "recordRetryHistoryCorrectionAgainstRealHost",
                    "diaryTextSaveReadAndReplayAgainstRealHost",
                    "managedHostStopAndRestartPreserveState",
                    "killedCorePreservesPendingReceiptOnRestart",
                    "stoppingAttachedRuntimeLeavesExternalCoreRunning",
                    "offlineMaintenanceRunnerRestoresProfileAndRefusesLiveWriter",
                    "coordinatedOfflinePausePreservesWorkspacePendingAndRestartsOnFailure",
                ]
            )
            + "✔ Test run with 7 tests passed after 1s.\n"
        )
        self.write("integration", self.integration)
        self.write(
            "backup",
            "Offline backup smoke passed: writer/desktop locks, snapshot/verify/restore, receipt replay and corruption refusal.\n",
        )

    def write(self, name, content):
        (self.logs / (name + ".log")).write_text(content)

    def test_actual_passes_exclude_suites_and_report_intentional_unit_skip(self):
        result = BETA.test_evidence(self.logs)
        self.assertEqual(result["dotnet"]["passed"], 121)
        self.assertEqual(result["swift"], {"passed": 1, "skipped": 1})
        self.assertEqual(result["live_integration"], {"passed": 7, "skipped": 0})

    def test_skipped_live_or_failed_core_cannot_be_release_evidence(self):
        self.write("integration", "➜ Test live() skipped.\n✔ Test run with 1 test passed after 1s.\n")
        with self.assertRaises(ValueError):
            BETA.test_evidence(self.logs)
        self.write("integration", self.integration)
        self.write("dotnet", "total: 121\nfailed: 1\n")
        with self.assertRaises(ValueError):
            BETA.test_evidence(self.logs)

    def test_missing_backup_or_required_lifecycle_case_refuses_evidence(self):
        self.write("backup", "process started but no successful roundtrip\n")
        with self.assertRaises(ValueError):
            BETA.test_evidence(self.logs)
        self.write(
            "backup",
            "Offline backup smoke passed: writer/desktop locks, snapshot/verify/restore, receipt replay and corruption refusal.\n",
        )
        self.write(
            "integration",
            self.integration.replace(
                "✔ Test coordinatedOfflinePausePreservesWorkspacePendingAndRestartsOnFailure() passed after 1s.\n",
                "",
            ),
        )
        with self.assertRaises(ValueError):
            BETA.test_evidence(self.logs)

    def test_missing_diary_integration_cannot_qualify_beta_two(self):
        self.write(
            "integration",
            self.integration.replace(
                "✔ Test diaryTextSaveReadAndReplayAgainstRealHost() passed after 1s.\n", ""
            ),
        )
        with self.assertRaises(ValueError):
            BETA.test_evidence(self.logs)

    def test_publish_refuses_non_main_without_calling_github(self):
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/develop",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(BETA, "run") as run,
        ):
            with self.assertRaises(ValueError):
                BETA.publish(self.root)
            run.assert_not_called()

    def test_publish_refuses_wrong_commit_before_upload(self):
        (self.root / "evidence.json").write_text(
            json.dumps({"version": BETA.config()["version"], "source_revision": "b" * 40})
        )
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/main",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(BETA, "run") as run,
        ):
            with self.assertRaises(ValueError):
                BETA.publish(self.root)
            run.assert_not_called()

    def assets(self):
        self.output = self.root / "assets"
        self.output.mkdir()
        version = BETA.config()["version"]
        for name, content in {
            f"LifeTracker-{version}-macos-arm64.zip": b"synthetic archive",
            "components.json": b"{}",
            "TESTING.md": b"synthetic instructions",
            "evidence.json": json.dumps(
                {
                    "format": 2,
                    "delivery": "main prerelease",
                    "offline_backup": {"passed": True},
                    "version": version,
                    "source_revision": "a" * 40,
                    "ui_acceptance": self.acceptance,
                }
            ).encode(),
        }.items():
            (self.output / name).write_bytes(content)
        (self.output / "SHA256SUMS.txt").write_text(
            "".join(
                hashlib.sha256(p.read_bytes()).hexdigest() + "  " + p.name + "\n"
                for p in self.output.iterdir()
                if p.is_file()
            )
        )

    def test_candidate_assets_cannot_be_published_even_if_source_matches_main(self):
        self.assets()
        evidence = json.loads((self.output / "evidence.json").read_text())
        evidence["delivery"] = "candidate artifact only"
        (self.output / "evidence.json").write_text(json.dumps(evidence))
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/main",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(BETA, "run") as mutate,
            patch.object(BETA.subprocess, "run") as gh,
        ):
            with self.assertRaises(ValueError):
                BETA.publish(self.output)
            mutate.assert_not_called()
            gh.assert_not_called()

    def test_mismatched_ui_evidence_is_rejected_before_github(self):
        self.assets()
        evidence = json.loads((self.output / "evidence.json").read_text())
        evidence["ui_acceptance"] = {"cases": "different qualification"}
        (self.output / "evidence.json").write_text(json.dumps(evidence))
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/main",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(BETA.subprocess, "run") as gh,
        ):
            with self.assertRaisesRegex(ValueError, "UI evidence"):
                BETA.publish(self.output)
            gh.assert_not_called()

    def test_existing_tag_is_never_moved_to_new_source(self):
        self.assets()
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/main",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(
                BETA.subprocess,
                "run",
                return_value=subprocess.CompletedProcess(
                    [], 0, json.dumps({"object": {"type": "commit", "sha": "b" * 40}})
                ),
            ) as gh,
        ):
            with self.assertRaises(ValueError):
                BETA.publish(self.output)
            self.assertEqual(gh.call_count, 1)

    def test_draft_with_foreign_asset_is_not_published(self):
        self.assets()
        replies = [
            subprocess.CompletedProcess([], 0, json.dumps({"object": {"type": "commit", "sha": "a" * 40}})),
            subprocess.CompletedProcess(
                [],
                0,
                json.dumps(
                    {"targetCommitish": "a" * 40, "isDraft": True, "assets": [{"name": "foreign-file"}]}
                ),
            ),
        ]
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/main",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(BETA.subprocess, "run", side_effect=replies),
            patch.object(BETA, "run") as mutate,
        ):
            with self.assertRaises(ValueError):
                BETA.publish(self.output)
            mutate.assert_not_called()

    def test_unexpected_asset_is_not_uploaded(self):
        self.assets()
        (self.output / "private-notes").write_text("synthetic")
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/main",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(BETA, "run") as run,
        ):
            with self.assertRaises(ValueError):
                BETA.publish(self.output)
            run.assert_not_called()

    def test_legacy_publication_cannot_create_or_upload_a_release(self):
        self.assets()
        with (
            patch.dict(
                os.environ,
                {
                    "GITHUB_REF": "refs/heads/main",
                    "GITHUB_REPOSITORY": BETA.REPOSITORY,
                    "GITHUB_SHA": "a" * 40,
                },
            ),
            patch.object(BETA.subprocess, "run", return_value=subprocess.CompletedProcess([], 1)),
            patch.object(BETA, "run") as mutate,
            self.assertRaisesRegex(ValueError, "retired"),
        ):
            BETA.publish(self.output)
        mutate.assert_not_called()

    def test_retired_cli_publish_is_rejected_without_network(self):
        with (
            patch.object(sys, "argv", ["beta_release.py", "publish", "--output", str(self.root)]),
            patch.object(sys, "stderr", io.StringIO()),
            patch.object(BETA, "publish") as publish,
            self.assertRaises(SystemExit) as exit,
        ):
            BETA.main()
        self.assertEqual(2, exit.exception.code)
        publish.assert_not_called()

    def test_version_matches_the_application_and_has_notes(self):
        self.assertRegex(BETA.config()["version"], r"^\d+\.\d+\.\d+-beta\.[1-9]\d*$")


class ManualAcceptanceTests(unittest.TestCase):
    def test_pending_or_failed_cases_cannot_publish(self):
        for state in ["pending", "fail"]:
            value = {
                "format": 1,
                "version": BETA.config()["version"],
                "cases": {key: state for key in BETA.MANUAL_CASES},
            }
            with (
                patch.object(Path, "read_text", return_value=json.dumps(value)),
                patch.object(BETA, "config", return_value={"version": value["version"]}),
            ):
                with self.assertRaises(ValueError):
                    BETA.manual_acceptance(required=True)

    def test_pass_requires_current_fingerprint_and_provenance(self):
        value = {
            "format": 1,
            "version": "0.1.0-beta.2",
            "cases": {key: "pass" for key in BETA.MANUAL_CASES},
            "product_fingerprint": "old",
            "qualified_at": "2026-12-01",
            "tester": "synthetic",
            "evidence": "synthetic",
        }
        with (
            patch.object(Path, "read_text", return_value=json.dumps(value)),
            patch.object(BETA, "config", return_value={"version": value["version"]}),
            patch.object(BETA, "product_fingerprint", return_value="new"),
        ):
            with self.assertRaises(ValueError):
                BETA.manual_acceptance(required=True)

    def test_current_complete_qualification_is_accepted(self):
        value = {
            "format": 1,
            "version": "0.1.0-beta.2",
            "cases": {key: "pass" for key in BETA.MANUAL_CASES},
            "product_fingerprint": "current",
            "qualified_at": "2026-12-01",
            "tester": "synthetic",
            "evidence": "synthetic",
        }
        with (
            patch.object(Path, "read_text", return_value=json.dumps(value)),
            patch.object(BETA, "config", return_value={"version": value["version"]}),
            patch.object(BETA, "product_fingerprint", return_value="current"),
        ):
            self.assertEqual(BETA.manual_acceptance(required=True), value)

    def test_release_record_itself_does_not_change_product_fingerprint(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            (root / "src").mkdir()
            (root / "configs/releases").mkdir(parents=True)
            (root / "tools").mkdir()
            source = root / "src/source.swift"
            source.write_text("synthetic source")
            record = root / BETA.ACCEPTANCE
            record.write_text("pending")
            for name in ["package_macos.py", "collect_notices.py", "dotnet.sh"]:
                (root / "tools" / name).write_text("synthetic tool")
            with patch.object(BETA, "ROOT", root):
                first = BETA.product_fingerprint()
                record.write_text("pass")
                self.assertEqual(first, BETA.product_fingerprint())
                source.write_text("changed source")
                self.assertNotEqual(first, BETA.product_fingerprint())


if __name__ == "__main__":
    unittest.main()
