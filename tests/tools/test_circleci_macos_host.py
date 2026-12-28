"""The free host launcher must reject other branches and hide registration credentials."""

import importlib.util
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("circleci_macos_host", ROOT / "tools/circleci_macos_host.py")
HOST = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(HOST)
CONT_SPEC = importlib.util.spec_from_file_location("circleci_continue", ROOT / "tools/circleci_continue.py")
CONT = importlib.util.module_from_spec(CONT_SPEC)
CONT_SPEC.loader.exec_module(CONT)


class CircleHostTests(unittest.TestCase):
    def environment(self):
        return {
            "CIRCLECI": "true",
            "CIRCLE_BRANCH": "release/0.1.0-beta.4",
            "LIFETRACKER_GITHUB_RUN_ID": "12345",
            HOST.TOKEN: "synthetic-registration-token",
            "PATH": os.defpath,
        }

    def test_only_assigned_release_on_native_circle_host_is_accepted(self):
        with (
            patch.object(HOST.platform, "system", return_value="Darwin"),
            patch.object(HOST.platform, "machine", return_value="arm64"),
        ):
            self.assertEqual(HOST.settings(self.environment())[0], "12345")
            for key, value in [
                ("CIRCLECI", "false"),
                ("CIRCLE_BRANCH", "main"),
                ("CIRCLE_BRANCH", "pull/1"),
                ("LIFETRACKER_GITHUB_RUN_ID", "123; other-command"),
                (HOST.TOKEN, ""),
            ]:
                environment = self.environment() | {key: value}
                with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                    HOST.settings(environment)
        with patch.object(HOST.platform, "machine", return_value="x86_64"):
            with self.assertRaises(ValueError):
                HOST.settings(self.environment())

    def test_job_processes_do_not_inherit_host_registration_or_api_tokens(self):
        environment = self.environment() | {"GH_TOKEN": "a", "GITHUB_TOKEN": "b", "CIRCLE_TOKEN": "c"}
        child = HOST.child_environment(environment)
        self.assertEqual(child["PATH"], os.defpath)
        self.assertFalse({HOST.TOKEN, "GH_TOKEN", "GITHUB_TOKEN", "CIRCLE_TOKEN"} & child.keys())

    def test_tampered_runner_archive_is_rejected_before_execution(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "runner.tar.gz"
            archive.write_bytes(b"untrusted archive")
            with self.assertRaisesRegex(ValueError, "checksum"):
                HOST.verify_archive(archive)

    def test_continuation_preserves_run_id_without_conflicting_setup_parameters(self):
        environment = self.environment() | {"CIRCLE_CONTINUATION_KEY": "synthetic-key"}
        result = CONT.payload(environment)
        self.assertEqual(result["parameters"], {"release_run_id": "12345", "host_jobs": 6})
        self.assertIn("m4pro.medium", result["configuration"])
        self.assertIn("command -v gh >/dev/null || brew install gh", result["configuration"])
        self.assertIn('tool_cache="$(dirname "$HOME")/runner/hostedtoolcache"', result["configuration"])
        self.assertIn('sudo mkdir -p "$tool_cache"', result["configuration"])
        self.assertIn("  github_run_id:", result["configuration"])
        self.assertIn("  release_run_id:", result["configuration"])
        for key, value in [("CIRCLE_BRANCH", "main"), ("CIRCLE_CONTINUATION_KEY", "")]:
            with self.subTest(key=key), self.assertRaises(ValueError):
                CONT.payload(environment | {key: value})

    def test_jobs_keep_the_workspace_path_but_remove_previous_job_files(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            with HOST.job_directory(root) as first:
                (first / "previous-job").write_text("synthetic")
                expected = first
            self.assertFalse(expected.exists())
            with HOST.job_directory(root) as second:
                self.assertEqual(second, expected)
                self.assertEqual(list(second.iterdir()), [])
            self.assertFalse(expected.exists())

    def test_engineering_branches_and_explicit_job_budget_are_validated(self):
        with (
            patch.object(HOST.platform, "system", return_value="Darwin"),
            patch.object(HOST.platform, "machine", return_value="arm64"),
        ):
            for branch in [
                "develop",
                "codex/behavior-evidence-policy",
                "release/0.1.0-beta.5",
                "hotfix/0.1.1",
            ]:
                self.assertEqual(HOST.settings(self.environment() | {"CIRCLE_BRANCH": branch})[0], "12345")
            for budget in ["0", "7", "-1", "1;command", "01"]:
                with self.subTest(budget=budget), self.assertRaises(ValueError):
                    HOST.settings(self.environment() | {"LIFETRACKER_NATIVE_JOBS": budget})
            self.assertEqual(HOST.job_limit({"LIFETRACKER_NATIVE_JOBS": "1"}), 1)
        result = CONT.payload(
            self.environment() | {"CIRCLE_CONTINUATION_KEY": "synthetic-key", "LIFETRACKER_NATIVE_JOBS": "1"}
        )
        self.assertEqual(result["parameters"]["host_jobs"], 1)
        with self.assertRaises(ValueError):
            CONT.payload(
                self.environment()
                | {"CIRCLE_CONTINUATION_KEY": "synthetic-key", "LIFETRACKER_NATIVE_JOBS": "7"}
            )

    def test_host_has_finite_job_and_wall_clock_limits(self):
        self.assertEqual(HOST.MAX_JOBS, 6)
        self.assertEqual(HOST.MAX_SECONDS, 3600)


if __name__ == "__main__":
    unittest.main()
