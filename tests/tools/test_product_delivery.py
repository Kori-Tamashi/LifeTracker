"""Negative publication/provenance cases; no remote mutations or user profiles."""

import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import yaml

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
import delivery as DELIVERY
import publish_product as PRODUCT


class ProductPublicationTests(unittest.TestCase):
    def setUp(self):
        self.source = PRODUCT.snapshot()
        self.files = PRODUCT.product(self.source, "a" * 40, "b" * 40)

    def test_engineering_material_stays_out_and_product_references_close(self):
        self.assertFalse(
            any(
                name.startswith(("tools/", "tests/", "docs/architecture/", "docs/delivery/"))
                for name in self.files
            )
        )
        self.assertNotIn("AGENTS.md", self.files)
        self.assertNotIn("coverlet", self.files["configs/dotnet/Directory.Packages.props"].decode())
        self.assertNotIn('"test"', self.files["configs/dotnet/global.json"].decode())
        self.assertNotIn("../../tests/", self.files["configs/dotnet/LifeTracker.slnx"].decode())
        self.assertIn("Скачать", self.files["README.md"].decode())
        self.assertEqual(self.files, PRODUCT.product(self.source, "a" * 40, "b" * 40))

    def test_product_checkout_keeps_personal_data_and_local_instructions_ignored(self):
        private = [
            "var/profile/data.sqlite",
            "copies/daily.zip",
            "private/interview.md",
            "local/settings.json",
            ".env",
            "profile.db",
            "bot.key",
            "AGENTS.md",
            "src/domain/AGENTS.md",
            "src/domain/bin/Debug/output.dll",
        ]
        with tempfile.TemporaryDirectory(prefix="lifetracker-product-ignore-") as directory:
            root = Path(directory)
            (root / ".gitignore").write_bytes(self.files[".gitignore"])
            subprocess.run(["git", "init", "--quiet", directory], check=True, capture_output=True)
            result = subprocess.run(
                ["git", "-c", "core.excludesFile=/dev/null", "check-ignore", "--no-index", "--stdin"],
                input="\n".join(private + ["README.md", "src/domain/Metric.cs"]) + "\n",
                cwd=root,
                text=True,
                capture_output=True,
                check=True,
            )
            self.assertEqual(set(private), set(result.stdout.splitlines()))

    def test_engineering_file_or_modified_product_is_rejected(self):
        with self.assertRaises(ValueError):
            PRODUCT.validate(dict(self.files, **{"tests/private.py": b"not a product"}))
        changed = dict(self.files)
        changed["README.md"] += b"changed"
        with self.assertRaisesRegex(ValueError, "digest"):
            PRODUCT.validate(changed)

    def test_missing_project_or_user_link_is_rejected(self):
        broken = dict(self.source)
        project = next(name for name in broken if name.endswith("LifeTracker.Kernel.csproj"))
        del broken[project]
        with self.assertRaisesRegex(ValueError, "project reference"):
            PRODUCT.product(broken, "a" * 40, "b" * 40)
        broken = dict(self.source)
        broken["docs/user/README.md"] += b"\n[Missing](missing.md)\n"
        with self.assertRaisesRegex(ValueError, "product link"):
            PRODUCT.product(broken, "a" * 40, "b" * 40)

    def test_embedded_route_manifest_cannot_be_omitted(self):
        self.assertIn("configs/api/routes.json", self.files)
        broken = dict(self.source)
        del broken["configs/api/routes.json"]
        with self.assertRaisesRegex(ValueError, "resource"):
            PRODUCT.product(broken, "a" * 40, "b" * 40)

    def test_product_cd_caller_grants_every_reusable_job_permission(self):
        caller = yaml.safe_load(self.files[".github/workflows/cd.yml"])
        reusable = yaml.safe_load(self.source[".github/workflows/cd.yml"])
        levels = {"none": 0, "read": 1, "write": 2}
        for name, job in reusable["jobs"].items():
            required = job.get("permissions", reusable.get("permissions", {}))
            for permission, level in required.items():
                with self.subTest(job=name, permission=permission):
                    self.assertGreaterEqual(
                        levels[caller["permissions"].get(permission, "none")], levels[level]
                    )

    def test_native_checks_run_in_one_cd_runner_before_promotion(self):
        ci = yaml.safe_load(self.source[".github/workflows/ci.yml"])["jobs"]
        self.assertEqual(len(ci), 7)
        self.assertTrue(all(job["runs-on"] == "ubuntu-24.04" for job in ci.values()))
        job = yaml.safe_load(self.source[".github/workflows/cd.yml"])["jobs"]["promote"]
        self.assertEqual(job["runs-on"], "macos-26")
        commands = "\n".join(step.get("run", "") for step in job["steps"])
        for command in [
            "verify_macos_runner.sh",
            "test_swift.py unit",
            "test_swift.py integration",
            "check_swift_coverage.py unit",
            "check_swift_coverage.py integration",
            "smoke_profile_backup.py",
            "delivery.py seal",
        ]:
            self.assertIn(command, commands)
            self.assertLess(commands.index(command), commands.index("delivery.py promote"))

    def test_ordinary_publication_keeps_workflow_bytes_pinned(self):
        source = dict(self.source)
        source["configs/delivery/bootstrap.json"] = json.dumps(
            {"format": 1, "workflow_revision": "c" * 40}
        ).encode()
        first = PRODUCT.product(source, "a" * 40, "b" * 40)
        second = PRODUCT.product(source, "d" * 40, "e" * 40)
        for name in ["ci", "cd"]:
            path = f".github/workflows/{name}.yml"
            self.assertEqual(first[path], second[path])
            self.assertIn(("c" * 40).encode(), first[path])
        self.assertNotEqual(first["configs/product.json"], second["configs/product.json"])
        self.assertIn(b"needs.source.outputs.revision", first[".github/workflows/ci.yml"])

    def test_pipeline_changes_require_explicit_bootstrap_upgrade(self):
        source = dict(self.source)
        source["configs/delivery/bootstrap.json"] = json.dumps(
            {"format": 1, "workflow_revision": "c" * 40}
        ).encode()

        def pinned(*args, **kwargs):
            if args[0] == "cat-file":
                return "commit"
            return self.source[args[1].split(":", 1)[1]]

        with patch.object(PRODUCT, "git", side_effect=pinned):
            PRODUCT.verify_bootstrap(source)
            source[".github/workflows/ci.yml"] += b"\n# changed\n"
            with self.assertRaisesRegex(ValueError, "upgrading"):
                PRODUCT.verify_bootstrap(source)


class DeliveryProvenanceTests(unittest.TestCase):
    def test_main_advance_never_overwrites_concurrent_publication(self):
        responses = [
            {"object": {"sha": "old"}},
            {"tree": {"sha": "old-tree"}},
            {"tree": [], "truncated": False},
            {"sha": "new-tree"},
            {"sha": "candidate"},
            {"object": {"sha": "concurrent"}},
        ]
        with (
            patch.object(DELIVERY, "gh", side_effect=responses) as remote,
            patch.object(DELIVERY, "git", return_value=""),
            self.assertRaisesRegex(ValueError, "main changed"),
        ):
            DELIVERY.publish_tree({"README.md": b"product"}, "a" * 40)
        self.assertFalse(any("PATCH" in call.args for call in remote.call_args_list))

    def test_standard_publication_updates_only_verified_nonforce_head(self):
        responses = [
            {"object": {"sha": "old"}},
            {"tree": {"sha": "old-tree"}},
            {"tree": [], "truncated": False},
            {"sha": "new-tree"},
            {"sha": "candidate"},
            {"object": {"sha": "old"}},
            {},
        ]
        with (
            patch.object(DELIVERY, "gh", side_effect=responses) as remote,
            patch.object(DELIVERY, "git", return_value=""),
        ):
            self.assertEqual("candidate", DELIVERY.publish_tree({"README.md": b"product"}, "a" * 40))
        self.assertEqual(
            (
                f"repos/{DELIVERY.REPOSITORY}/git/refs/heads/main",
                "PATCH",
                {"sha": "candidate", "force": False},
            ),
            remote.call_args_list[-1].args,
        )

    def test_standard_cd_refuses_workflow_creation_or_updates(self):
        import hashlib

        path = ".github/workflows/ci.yml"
        content = b"name: CI\n"
        sha = hashlib.sha1(b"blob " + str(len(content)).encode() + b"\0" + content).hexdigest()
        entries = [{"path": path, "type": "blob", "sha": sha}]
        DELIVERY.require_stable_workflows({path: content}, entries)
        for files, tree in [({path: content}, []), ({path: content + b"# changed"}, entries), ({}, entries)]:
            with self.subTest(files=files), self.assertRaisesRegex(ValueError, "authorized"):
                DELIVERY.require_stable_workflows(files, tree)

    def test_native_candidate_cannot_cross_cd_run_or_attempt(self):
        record = {"native_run_id": "42", "native_run_attempt": 2}
        with patch.dict("os.environ", {"GITHUB_RUN_ID": "42", "GITHUB_RUN_ATTEMPT": "2"}):
            DELIVERY.require_native_attempt(record)
            for invalid in [{}, {**record, "native_run_id": "43"}, {**record, "native_run_attempt": 1}]:
                with self.subTest(record=invalid), self.assertRaises(ValueError):
                    DELIVERY.require_native_attempt(invalid)

    def run_record(self):
        return {
            "status": "completed",
            "conclusion": "success",
            "head_sha": "a" * 40,
            "head_branch": "develop",
            "head_repository": {"full_name": DELIVERY.REPOSITORY},
            "event": "push",
            "path": ".github/workflows/ci.yml",
            "run_attempt": 1,
        }

    def jobs(self):
        names = ["lint", "critical-mutations", "ci-gate"]
        names += [
            f"{name} ({platform})"
            for name in ["build", "unit", "integration", "e2e"]
            for platform in ["ubuntu-24.04"]
        ]
        return {"jobs": [{"name": name, "conclusion": "success"} for name in names]}

    def test_success_requires_all_pyramid_jobs_on_same_attempt_and_develop(self):
        with (
            patch.object(DELIVERY, "gh", side_effect=[self.run_record(), self.jobs()]),
            patch.object(DELIVERY, "git") as git,
        ):
            DELIVERY.require_ci("1", "a" * 40, 1)
            git.assert_called_once_with("merge-base", "--is-ancestor", "a" * 40, "origin/develop")
        for key, value in [
            ("conclusion", "failure"),
            ("head_branch", "main"),
            ("event", "pull_request"),
            ("head_sha", "b" * 40),
            ("run_attempt", 2),
            ("path", ".github/workflows/other.yml"),
        ]:
            record = self.run_record()
            record[key] = value
            with patch.object(DELIVERY, "gh", return_value=record), self.assertRaises(ValueError):
                DELIVERY.require_ci("1", "a" * 40, 1)

    def test_skipped_missing_or_failed_matrix_job_blocks_delivery(self):
        for mode in ["skipped", "failure", "missing"]:
            jobs = self.jobs()
            if mode == "missing":
                jobs["jobs"].pop()
            else:
                jobs["jobs"][-1]["conclusion"] = mode
            with (
                patch.object(DELIVERY, "gh", side_effect=[self.run_record(), jobs]),
                self.assertRaises(ValueError),
            ):
                DELIVERY.require_ci("1", "a" * 40, 1)

    def test_release_uses_matching_stabilization_branch_without_future_develop_changes(self):
        version = DELIVERY.config()["version"]
        for branch in [f"release/{version}", f"hotfix/{version}"]:
            record = self.run_record()
            record["head_branch"] = branch
            with (
                patch.object(DELIVERY, "gh", side_effect=[record, self.jobs()]),
                patch.object(DELIVERY, "git", side_effect=["", "a" * 40]) as git,
            ):
                DELIVERY.require_ci("1", "a" * 40, 1, mode="release")
                self.assertEqual(
                    ("merge-base", "--is-ancestor", "a" * 40, f"origin/{branch}"), git.call_args_list[0].args
                )
                self.assertEqual(("rev-parse", f"origin/{branch}"), git.call_args_list[1].args)
            with patch.object(DELIVERY, "gh", return_value=record), self.assertRaises(ValueError):
                DELIVERY.require_ci("1", "a" * 40, 1, mode="showcase")

    def test_release_rejects_develop_wrong_version_and_stale_branch_head(self):
        for branch in ["develop", "main", "release/99.0.0-beta.1", "feature/unreviewed"]:
            record = self.run_record()
            record["head_branch"] = branch
            with patch.object(DELIVERY, "gh", return_value=record), self.assertRaises(ValueError):
                DELIVERY.require_ci("1", "a" * 40, 1, mode="release")
        record = self.run_record()
        record["head_branch"] = "release/" + DELIVERY.config()["version"]
        with (
            patch.object(DELIVERY, "gh", side_effect=[record, self.jobs()]),
            patch.object(DELIVERY, "git", side_effect=["", "b" * 40]),
            self.assertRaisesRegex(ValueError, "advanced"),
        ):
            DELIVERY.require_ci("1", "a" * 40, 1, mode="release")
