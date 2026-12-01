#!/usr/bin/env python3
"""Build/verify/install a local ad-hoc signed desktop bundle; never copy runtime data."""

import argparse
import hashlib
import json
import os
import platform
import plistlib
import re
import shutil
import subprocess
import tempfile
import uuid
from pathlib import Path, PurePosixPath

ROOT = Path(__file__).resolve().parents[1]
IDENTIFIER = "io.github.kori-tamashi.lifetracker"
EXECUTABLE = "Contents/MacOS/LifeTrackerDesktop"
MANIFEST = "Contents/Resources/package.json"
RUNTIME_NOTICES = {
    f"Contents/Resources/ThirdParty/{name}-{kind}.txt"
    for name in ["NETCore", "AspNetCore"]
    for kind in ["LICENSE", "NOTICES"]
}
NOTICE_FILES = {
    f"Contents/Resources/ThirdParty/{name}"
    for name in ["MIT.txt", "Apache-2.0.txt", "SQLite.txt", "NOTICES.txt", "components.json"]
}
FILES = {"Contents/Info.plist", EXECUTABLE, MANIFEST, "Contents/_CodeSignature/CodeResources"}


def run(*args, **kwargs):
    return subprocess.run(args, check=True, **kwargs)


def verify(bundle):
    if bundle.is_symlink() or not bundle.is_dir():
        raise ValueError("Expected a real application directory")
    entries = list(bundle.rglob("*"))
    if any(p.is_symlink() for p in entries):
        raise ValueError("Application links are not supported")
    if not FILES <= {p.relative_to(bundle).as_posix() for p in entries if p.is_file()}:
        raise ValueError("Missing application files")
    info = plistlib.loads((bundle / "Contents/Info.plist").read_bytes())
    if info.get("CFBundleIdentifier") != IDENTIFIER or info.get("CFBundleExecutable") != "LifeTrackerDesktop":
        raise ValueError("Unexpected application identity")
    manifest = json.loads((bundle / MANIFEST).read_text())
    if (
        manifest.get("format") not in (1, 2, 3, 4)
        or manifest.get("executable") != EXECUTABLE
        or not isinstance(manifest.get("working_tree_dirty", False), bool)
        or not re.fullmatch(r"[0-9a-f]{40}", manifest.get("source_revision", ""))
    ):
        raise ValueError("Unexpected application manifest")
    core_files = manifest.get("core_files", {})
    if not isinstance(core_files, dict) or (manifest["format"] == 1 and core_files):
        raise ValueError("Unexpected core manifest")
    if (
        manifest["format"] >= 2
        and not {
            "Contents/Resources/Core/LifeTracker.Host.dll",
            "Contents/Resources/Core/LifeTracker.Host.runtimeconfig.json",
            "Contents/Resources/Core/LifeTracker.Host.deps.json",
        }
        <= core_files.keys()
    ):
        raise ValueError("Missing core host files")
    for name, digest in core_files.items():
        parts = PurePosixPath(name).parts
        if (
            len(parts) < 4
            or parts[:3] != ("Contents", "Resources", "Core")
            or ".." in parts
            or "\\" in name
            or str(PurePosixPath(name)) != name
            or (
                Path(name).suffix not in {".dll", ".dylib", ".json"}
                and not (manifest["format"] == 4 and name == "Contents/Resources/Core/LifeTracker.Host")
            )
            or not re.fullmatch(r"[0-9a-f]{64}", digest)
        ):
            raise ValueError("Invalid core file manifest")
    if manifest["format"] == 4:
        required = {"LifeTracker.Host", "libhostfxr.dylib", "libhostpolicy.dylib", "libcoreclr.dylib"}
        if (
            not {"Contents/Resources/Core/" + name for name in required} <= core_files.keys()
            or manifest.get("requires_runtime") is not None
        ):
            raise ValueError("Incomplete self-contained runtime")
        if not os.access(bundle / "Contents/Resources/Core/LifeTracker.Host", os.X_OK):
            raise ValueError("Bundled Core is not executable")
    notice_files = manifest.get("notice_files", {})
    if not isinstance(notice_files, dict) or set(notice_files) != (
        (NOTICE_FILES | RUNTIME_NOTICES)
        if manifest["format"] == 4
        else NOTICE_FILES
        if manifest["format"] == 3
        else set()
    ):
        raise ValueError("Unexpected third-party notices")
    for digest in notice_files.values():
        if not isinstance(digest, str) or not re.fullmatch(r"[0-9a-f]{64}", digest):
            raise ValueError("Invalid notice digest")
    if {
        p.relative_to(bundle).as_posix() for p in entries if p.is_file()
    } != FILES | core_files.keys() | notice_files.keys():
        raise ValueError("Unexpected or missing application files")
    for name, digest in (core_files | notice_files).items():
        if hashlib.sha256((bundle / name).read_bytes()).hexdigest() != digest:
            raise ValueError("Core file checksum mismatch")
    if not os.access(bundle / EXECUTABLE, os.X_OK):
        raise ValueError("Application is not executable")
    run("codesign", "--verify", "--deep", "--strict", str(bundle))


def matching_process(pattern, executables):
    candidates = subprocess.run(["pgrep", "-f", pattern], capture_output=True, text=True, check=False)
    if candidates.returncode == 1:
        return False
    if candidates.returncode != 0 or not candidates.stdout:
        return True  # Refuse replacement if process inspection is unavailable.
    for pid in candidates.stdout.splitlines():
        if not pid.isdecimal():
            return True
        result = subprocess.run(["ps", "-p", pid, "-o", "comm="], capture_output=True, text=True, check=False)
        if result.returncode != 0:
            continue  # Candidate exited before inspection.
        if not result.stdout or Path(result.stdout.strip()).name in executables:
            return True
    return False


def replace_bundle(source, destination):
    """Only replace a verified generated bundle; restore the old bundle if rename fails."""
    verify(source)
    if destination.suffix != ".app" or destination.is_symlink():
        raise ValueError("Destination must be a real .app path")
    if source.resolve().is_relative_to(destination.resolve()) or destination.resolve().is_relative_to(
        source.resolve()
    ):
        raise ValueError("Source and destination must be separate directories")
    if destination.exists():
        verify(destination)
    if matching_process(r"(^|/)LifeTrackerDesktop([[:space:]]|$)", {"LifeTrackerDesktop"}):
        raise ValueError("Quit LifeTracker before building or installing an update")
    for host_name in ["LifeTracker.Host.dll", "LifeTracker.Host"]:
        host = str((destination / "Contents/Resources/Core" / host_name).resolve())
        host_pattern = r"(^|[[:space:]])" + re.escape(host) + r"([[:space:]]|$)"
        if matching_process(host_pattern, {"dotnet", "LifeTracker.Host"}):
            raise ValueError("Stop the core using the destination bundle before updating it")
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".lifetracker-install-", dir=destination.parent) as temporary:
        stage = Path(temporary) / "LifeTracker.app"
        previous = destination.parent / (".lifetracker-previous-" + uuid.uuid4().hex + ".app")
        shutil.copytree(source, stage)
        verify(stage)
        if destination.exists():
            destination.rename(previous)
        try:
            stage.rename(destination)
        except BaseException:
            if previous.exists():
                try:
                    previous.rename(destination)
                except OSError as recovery_error:
                    raise RuntimeError(f"Previous application preserved at {previous}") from recovery_error
            raise
        if previous.exists():
            shutil.rmtree(previous)


def prepare_core(destination):
    if platform.machine() != "arm64":
        raise ValueError("The qualified native distribution currently supports Apple Silicon only")
    if destination.exists():
        raise ValueError("Use a new prepared Core directory")
    run(
        "sh",
        str(ROOT / "tools/dotnet.sh"),
        "restore-host",
        "--runtime",
        "osx-arm64",
        "--locked-mode",
        "-p:SelfContained=true",
    )
    run(
        "sh",
        str(ROOT / "tools/dotnet.sh"),
        "publish-host",
        "--configuration",
        "Release",
        "--runtime",
        "osx-arm64",
        "--self-contained",
        "true",
        "--no-restore",
        "-p:UseAppHost=true",
        "-p:DebugType=None",
        "-p:DebugSymbols=false",
        "-p:UseSharedCompilation=false",
        "-m:1",
        "-nr:false",
        "--output",
        str(destination.resolve()),
    )

    from beta_release import product_fingerprint

    prepared = {
        "format": 1,
        "source_revision": run(
            "git", "-C", str(ROOT), "rev-parse", "HEAD", capture_output=True, text=True
        ).stdout.strip(),
        "working_tree_dirty": bool(
            run("git", "-C", str(ROOT), "status", "--porcelain", capture_output=True, text=True).stdout
        ),
        "source_fingerprint": product_fingerprint(),
        "files": {
            p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in destination.iterdir() if p.is_file()
        },
    }
    (destination / "core-build.json").write_text(json.dumps(prepared, indent=2) + "\n")


def verify_prepared(directory, revision, dirty):
    from beta_release import product_fingerprint

    prepared = json.loads((directory / "core-build.json").read_text())
    if (
        prepared["format"] != 1
        or prepared["source_revision"] != revision
        or prepared["working_tree_dirty"] != dirty
        or prepared["source_fingerprint"] != product_fingerprint()
    ):
        raise ValueError("Prepared Core belongs to different source; run prepare-core for this checkout")
    actual = {
        p.name: hashlib.sha256(p.read_bytes()).hexdigest()
        for p in directory.iterdir()
        if p.is_file() and p.name != "core-build.json"
    }
    if actual != prepared["files"]:
        raise ValueError("Prepared Core bytes have changed")


def build(destination, prebuilt=False, prepared_core=None):
    if prepared_core is None:
        if prebuilt:
            raise ValueError("--prebuilt requires --core-directory; assembly must never compile implicitly")
        with tempfile.TemporaryDirectory(prefix="lifetracker-core-") as temporary:
            published = Path(temporary) / "Core"
            prepare_core(published)
            return build(destination, False, published)
    package = str(ROOT / "src/bootstrap/macos/LifeTrackerDesktop")
    if not prebuilt:
        run(
            "swift",
            "build",
            "--package-path",
            package,
            "--configuration",
            "release",
            "--product",
            "LifeTrackerDesktop",
        )
    output = run(
        "swift",
        "build",
        "--package-path",
        package,
        "--configuration",
        "release",
        "--show-bin-path",
        capture_output=True,
        text=True,
    ).stdout.strip()
    revision = run("git", "-C", str(ROOT), "rev-parse", "HEAD", capture_output=True, text=True).stdout.strip()
    dirty = bool(run("git", "-C", str(ROOT), "status", "--porcelain", capture_output=True, text=True).stdout)
    with tempfile.TemporaryDirectory(prefix="lifetracker-package-") as temporary:
        bundle = Path(temporary) / "LifeTracker.app"
        (bundle / "Contents/MacOS").mkdir(parents=True)
        (bundle / "Contents/Resources").mkdir()
        shutil.copy2(Path(output) / "LifeTrackerDesktop", bundle / EXECUTABLE)
        shutil.copy2(ROOT / "configs/macos/Info.plist", bundle / "Contents/Info.plist")
        core = bundle / "Contents/Resources/Core"
        core.mkdir()
        published = prepared_core.resolve(strict=True)
        verify_prepared(published, revision, dirty)
        runtime_config = json.loads((published / "LifeTracker.Host.runtimeconfig.json").read_text())[
            "runtimeOptions"
        ]
        if (
            "framework" in runtime_config
            or "frameworks" in runtime_config
            or not runtime_config.get("includedFrameworks")
        ):
            raise ValueError("Prepared Core must be self-contained")
        selected = (
            list(published.glob("*.dll"))
            + list(published.glob("*.dylib"))
            + [
                published / "LifeTracker.Host",
                published / "LifeTracker.Host.deps.json",
                published / "LifeTracker.Host.runtimeconfig.json",
            ]
        )
        for source in selected:
            target = core / source.name
            shutil.copy2(source, target)
            if target.suffix == ".dylib" or target.name == "LifeTracker.Host":
                run("codesign", "--force", "--sign", "-", "--timestamp=none", str(target))
        core_files = {
            p.relative_to(bundle).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted(core.rglob("*"))
            if p.is_file()
        }
        third_party = bundle / "Contents/Resources/ThirdParty"
        from collect_notices import collect as collect_notices

        collect_notices(third_party, include_runtime=True)
        notice_files = {
            p.relative_to(bundle).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted(third_party.iterdir())
        }
        release = json.loads((ROOT / "configs/releases/beta.json").read_text())
        manifest = {
            "format": 4,
            "release_version": release["version"],
            "release_channel": release["channel"],
            "notice_files": notice_files,
            "source_revision": revision,
            "working_tree_dirty": dirty,
            "executable": EXECUTABLE,
            "core_files": core_files,
            "requires_runtime": None,
            "architecture": platform.machine(),
        }
        (bundle / MANIFEST).write_text(json.dumps(manifest, indent=2) + "\n")
        run("codesign", "--force", "--sign", "-", "--timestamp=none", str(bundle))
        replace_bundle(bundle, destination)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    build_parser = commands.add_parser("build")
    build_parser.add_argument("--destination", type=Path, default=ROOT / "var/build/LifeTracker.app")
    build_parser.add_argument(
        "--prebuilt", action="store_true", help="Assemble Release outputs without compiling or restoring"
    )
    build_parser.add_argument("--core-directory", type=Path)
    commands.add_parser("prepare-core").add_argument("--output", type=Path, required=True)
    commands.add_parser("verify").add_argument("bundle", type=Path)
    install = commands.add_parser("install")
    install.add_argument("bundle", type=Path)
    install.add_argument("--destination", type=Path, required=True)
    args = parser.parse_args()
    if args.command == "build":
        build(args.destination.absolute(), args.prebuilt, args.core_directory)
    elif args.command == "prepare-core":
        prepare_core(args.output.absolute())
    elif args.command == "verify":
        verify(args.bundle)
    else:
        replace_bundle(args.bundle, args.destination.absolute())
    print("Local application package check completed.")


if __name__ == "__main__":
    main()
