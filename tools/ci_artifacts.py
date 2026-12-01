#!/usr/bin/env python3
"""Transfer exact built binaries between jobs; attest every archived byte and source commit."""

import argparse
import hashlib
import json
import platform
import subprocess
import tarfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def revision():
    return subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()


def pack(destination, native):
    if subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True).strip():
        raise ValueError("Build artifact requires an unchanged committed checkout")
    destination.mkdir(parents=True, exist_ok=False)
    projects = sorted(
        p
        for base in ["src", "tests"]
        for p in (ROOT / base).rglob("*.csproj")
        if not {"bin", "obj", ".build"} & set(p.relative_to(ROOT).parts)
    )
    directories = [project.parent / "bin/Debug/net10.0" for project in projects]
    if native:
        directories += [ROOT / "tests" / level / "macos/.build" for level in ["unit", "integration"]]
        directories += [ROOT / "var/build/LifeTracker.app"]
    if not directories or any(not p.is_dir() for p in directories):
        raise ValueError("Built output is missing")
    archive = destination / "binaries.tar.gz"
    with tarfile.open(archive, "w:gz") as tar:
        for directory in directories:
            tar.add(directory, arcname=directory.relative_to(ROOT).as_posix())
    manifest = {
        "format": 1,
        "source_revision": revision(),
        "platform": platform.system(),
        "architecture": platform.machine(),
        "workspace_path": str(ROOT),
        "archive_sha256": hashlib.sha256(archive.read_bytes()).hexdigest(),
    }
    (destination / "build.json").write_text(json.dumps(manifest, indent=2) + "\n")


def unpack(directory):
    manifest = json.loads((directory / "build.json").read_text())
    archive = directory / "binaries.tar.gz"
    if manifest != {
        "format": 1,
        "source_revision": revision(),
        "platform": platform.system(),
        "architecture": platform.machine(),
        "workspace_path": str(ROOT),
        "archive_sha256": hashlib.sha256(archive.read_bytes()).hexdigest(),
    }:
        raise ValueError("Build artifact does not match checked-out source, platform, workspace, or digest")
    with tarfile.open(archive, "r:gz") as tar:
        for member in tar.getmembers():
            parts = Path(member.name).parts
            allowed = (
                (parts and parts[0] in {"src", "tests"} and ("bin" in parts or ".build" in parts))
                or member.name == "var/build/LifeTracker.app"
                or member.name.startswith("var/build/LifeTracker.app/")
            )
            if not allowed or ".." in parts or member.isdev() or Path(member.name).is_absolute():
                raise ValueError("Unexpected build artifact path")
        tar.extractall(ROOT, filter="data")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["pack", "unpack"])
    parser.add_argument("directory", type=Path)
    parser.add_argument("--native", action="store_true")
    args = parser.parse_args()
    if args.command == "pack":
        pack(args.directory, args.native)
    else:
        unpack(args.directory)


if __name__ == "__main__":
    main()
