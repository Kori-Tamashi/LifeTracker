"""Negative publication/provenance cases; no remote mutations or user profiles."""

import sys
import unittest
from pathlib import Path
from unittest.mock import patch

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


class DeliveryProvenanceTests(unittest.TestCase):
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
        names = ["lint", "lint-macos", "critical-mutations", "ci-gate", "release-candidate"]
        names += [
            f"{name} ({platform})"
            for name in ["build", "unit", "integration", "e2e"]
            for platform in ["ubuntu-24.04", "macos-26"]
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
