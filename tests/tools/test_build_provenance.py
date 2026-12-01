"""Prepared binaries and job archives must match their source and immutable bytes."""

import hashlib
import io
import json
import platform
import sys
import tarfile
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools"))
import beta_release as SOURCE
import ci_artifacts as ARTIFACTS
import package_macos as PACKAGE


class BuildProvenanceTests(unittest.TestCase):
    def test_prepared_core_rejects_different_source_or_modified_bytes(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            (root / "Core.dll").write_bytes(b"synthetic binary")
            record = {
                "format": 1,
                "source_revision": "a" * 40,
                "working_tree_dirty": False,
                "source_fingerprint": "synthetic-fingerprint",
                "files": {"Core.dll": hashlib.sha256(b"synthetic binary").hexdigest()},
            }
            (root / "core-build.json").write_text(json.dumps(record))
            with patch.object(SOURCE, "product_fingerprint", return_value="synthetic-fingerprint"):
                PACKAGE.verify_prepared(root, "a" * 40, False)
                for revision, dirty in [("b" * 40, False), ("a" * 40, True)]:
                    with self.assertRaises(ValueError):
                        PACKAGE.verify_prepared(root, revision, dirty)
                (root / "Core.dll").write_bytes(b"changed")
                with self.assertRaisesRegex(ValueError, "bytes"):
                    PACKAGE.verify_prepared(root, "a" * 40, False)

    def test_transfer_archive_rejects_source_mismatch_and_unsafe_paths(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            for name in [
                "../escaped",
                "/absolute",
                "tools/injected.py",
                "var/build/LifeTracker.app-extra/secret",
            ]:
                with tarfile.open(artifacts / "binaries.tar.gz", "w:gz") as tar:
                    member = tarfile.TarInfo(name)
                    member.size = 1
                    tar.addfile(member, io.BytesIO(b"x"))
                record = {
                    "format": 1,
                    "source_revision": "a" * 40,
                    "platform": platform.system(),
                    "architecture": platform.machine(),
                    "workspace_path": str(root),
                    "archive_sha256": hashlib.sha256(
                        (artifacts / "binaries.tar.gz").read_bytes()
                    ).hexdigest(),
                }
                (artifacts / "build.json").write_text(json.dumps(record))
                with (
                    patch.object(ARTIFACTS, "ROOT", root),
                    patch.object(ARTIFACTS, "revision", return_value="a" * 40),
                ):
                    with self.assertRaises(ValueError):
                        ARTIFACTS.unpack(artifacts)
                with (
                    patch.object(ARTIFACTS, "revision", return_value="b" * 40),
                    self.assertRaises(ValueError),
                ):
                    ARTIFACTS.unpack(artifacts)
            self.assertFalse((root / "escaped").exists())

    def test_valid_archive_requires_same_workspace_for_swift_build_metadata(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            artifacts = root / "artifacts"
            artifacts.mkdir()
            name = "src/domain/Fixture/bin/Debug/net10.0/Fixture.dll"
            with tarfile.open(artifacts / "binaries.tar.gz", "w:gz") as tar:
                member = tarfile.TarInfo(name)
                member.size = 1
                tar.addfile(member, io.BytesIO(b"x"))
            record = {
                "format": 1,
                "source_revision": "a" * 40,
                "platform": platform.system(),
                "architecture": platform.machine(),
                "workspace_path": str(root),
                "archive_sha256": hashlib.sha256((artifacts / "binaries.tar.gz").read_bytes()).hexdigest(),
            }
            (artifacts / "build.json").write_text(json.dumps(record))
            with (
                patch.object(ARTIFACTS, "ROOT", root),
                patch.object(ARTIFACTS, "revision", return_value="a" * 40),
            ):
                ARTIFACTS.unpack(artifacts)
                self.assertEqual(b"x", (root / name).read_bytes())
                record["workspace_path"] = "/different-workspace"
                (artifacts / "build.json").write_text(json.dumps(record))
                with self.assertRaisesRegex(ValueError, "workspace"):
                    ARTIFACTS.unpack(artifacts)
