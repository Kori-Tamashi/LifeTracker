"""Verify pipeline invariants rather than treating a valid YAML file as a successful build."""

import re
import unittest
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[2]


class PipelineStructureTests(unittest.TestCase):
    def setUp(self):
        self.ci = yaml.safe_load((ROOT / ".github/workflows/ci.yml").read_text())
        self.cd = yaml.safe_load((ROOT / ".github/workflows/cd.yml").read_text())

    def test_linux_lineage_never_waits_for_macos_runner(self):
        jobs = self.ci["jobs"]

        def ancestors(name):
            needs = jobs[name].get("needs", [])
            if isinstance(needs, str):
                needs = [needs]
            return set(needs).union(*(ancestors(parent) for parent in needs))

        for name in ["build-linux", "unit-linux", "integration-linux", "e2e-linux"]:
            for parent in ancestors(name):
                self.assertTrue(jobs[parent]["runs-on"].startswith("ubuntu"))
        self.assertFalse(ancestors("build-macos"))

    def test_aggregate_requires_every_product_job_and_candidate_waits_for_gate(self):
        jobs = self.ci["jobs"]
        self.assertEqual(set(jobs) - {"ci-gate", "release-candidate"}, set(jobs["ci-gate"]["needs"]))
        self.assertEqual("always()", jobs["ci-gate"]["if"])
        self.assertEqual("ci-gate", jobs["release-candidate"]["needs"])
        self.assertEqual({"ci.yml", "cd.yml"}, {p.name for p in (ROOT / ".github/workflows").glob("*.yml")})

    def test_test_jobs_and_cd_do_not_build_or_restore(self):
        for key, job in {**self.ci["jobs"], **self.cd["jobs"]}.items():
            if key.startswith(("unit-", "integration-", "e2e-")) or key in self.cd["jobs"]:
                commands = "\n".join(step.get("run", "") for step in job["steps"])
                self.assertIsNone(
                    re.search(
                        r"\b(?:swift|dotnet)\s+(?:build|restore|publish)\b|package_macos\.py\s+build\b",
                        commands,
                    )
                )
                self.assertNotIn("tools/dotnet.sh build", commands)
        for name in ["unit-macos", "integration-macos"]:
            commands = "\n".join(step.get("run", "") for step in self.ci["jobs"][name]["steps"])
            self.assertIn("--skip-build", commands)

    def test_external_actions_are_pinned_to_immutable_commits(self):
        for workflow in [self.ci, self.cd]:
            for job in workflow["jobs"].values():
                for step in job["steps"]:
                    if "uses" in step:
                        self.assertRegex(step["uses"], r"^[^@]+@[0-9a-f]{40}$")

    def test_only_standard_github_hosted_runners_are_used(self):
        for workflow in (self.ci, self.cd):
            for job in workflow["jobs"].values():
                self.assertIn(job["runs-on"], {"ubuntu-24.04", "macos-26"})
