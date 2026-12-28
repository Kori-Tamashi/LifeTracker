#!/usr/bin/env python3
"""Validate beta metadata and immutable legacy evidence; delivery uses tools/delivery.py."""

import argparse
import hashlib
import json
import os
import plistlib
import re
import subprocess
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REPOSITORY = "Kori-Tamashi/LifeTracker"
ACCEPTANCE = "configs/releases/beta-acceptance.json"
MANUAL_CASES = {
    "state_restart",
    "state_revision",
    "menu_reopen",
    "backup_restore",
    "automatic_backup",
    "draft_during_backup",
    "journal_source_history",
    "journal_voice_note",
    "journal_local_reply",
    "journal_behavior_evidence",
    "journal_behavior_reconfirmation",
    "journal_memory_reply_refresh",
}


def product_fingerprint():
    """Bind UI qualification to source/configuration, excluding its own record and build outputs."""
    files = []
    excluded = {"bin", "obj", ".build", ".swiftpm", "node_modules", "__pycache__", ".git"}
    for name in ["src", "configs"]:
        for directory, children, names in os.walk(ROOT / name):
            children[:] = sorted(p for p in children if p not in excluded)
            for filename in sorted(names):
                path = Path(directory) / filename
                if filename == ".DS_Store" or path.relative_to(ROOT).as_posix() == ACCEPTANCE:
                    continue
                if not path.resolve().is_relative_to(ROOT.resolve()):
                    raise ValueError("Qualification input escapes repository")
                files.append(path)
    files.extend(ROOT / "tools" / name for name in ["package_macos.py", "collect_notices.py", "dotnet.sh"])
    digest = hashlib.sha256()
    for path in sorted(files):
        digest.update(path.relative_to(ROOT).as_posix().encode() + b"\0")
        digest.update(hashlib.sha256(path.read_bytes()).digest())
    return digest.hexdigest()


def manual_acceptance(required=False):
    record = json.loads((ROOT / ACCEPTANCE).read_text())
    if record.get("format") != 1 or record.get("version") != config()["version"]:
        raise ValueError("Manual acceptance version/format mismatch")
    cases = record.get("cases")
    if (
        not isinstance(cases, dict)
        or set(cases) != MANUAL_CASES
        or any(v not in ["pending", "pass", "fail"] for v in cases.values())
    ):
        raise ValueError("Incomplete or invalid manual acceptance cases")
    passed = all(v == "pass" for v in cases.values())
    if passed and (
        record.get("product_fingerprint") != product_fingerprint()
        or not record.get("qualified_at")
        or not record.get("tester")
        or not record.get("evidence")
    ):
        raise ValueError("Manual acceptance is stale or missing provenance")
    if required and not passed:
        raise ValueError("Publication requires completed beta UI acceptance")
    return record


def run(*args, **kwargs):
    return subprocess.run(args, check=True, **kwargs)


def config():
    value = json.loads((ROOT / "configs/releases/beta.json").read_text())
    if not re.fullmatch(r"\d+\.\d+\.\d+-beta\.[1-9]\d*", value["version"]) or value["channel"] != "beta":
        raise ValueError("Expected a numbered beta version")
    info = plistlib.loads((ROOT / "configs/macos/Info.plist").read_bytes())
    expected = {
        "CFBundleShortVersionString": value["app_version"],
        "CFBundleVersion": value["build_number"],
        "LSMinimumSystemVersion": value["minimum_macos"],
        "LifeTrackerReleaseVersion": value["version"],
        "LifeTrackerReleaseChannel": "beta",
    }
    if any(info.get(key) != item for key, item in expected.items()):
        raise ValueError("Release configuration and Info.plist differ")
    if value["architecture"] != "arm64" or value["notes"] != f"docs/releases/v{value['version']}.md":
        raise ValueError("Unexpected beta architecture or release notes path")
    if not (ROOT / value["notes"]).is_file():
        raise ValueError("Release notes missing")
    return value


def test_evidence(logs):
    contents = {
        name: (logs / f"{name}.log").read_text()
        for name in ["tooling", "dotnet", "swift", "integration", "backup"]
    }
    original = contents.copy()
    contents = {name: re.sub(r"\x1b\[[0-?]*[ -/]*[@-~]", "", text) for name, text in contents.items()}
    tooling = re.search(r"Ran (\d+) tests?", contents["tooling"])
    dotnet = re.search(r"(?:total|итог):\s*(\d+)", contents["dotnet"], re.I)
    if not tooling or not re.search(r"^OK\s*$", contents["tooling"], re.M):
        raise ValueError("Tooling test result missing")
    if not dotnet or not re.search(r"(?:failed|сбой):\s*0\s*$", contents["dotnet"], re.I | re.M):
        raise ValueError("Successful .NET test summary missing")

    def swift_tests(name):
        text = contents[name]
        passed = len(re.findall(r"^.*✔ Test .+\(\) passed after", text, re.M))
        skipped = len(re.findall(r"^.*Test .+\(\) skipped\.", text, re.M))
        if not passed or "✘" in text or "Test run with " not in text:
            raise ValueError("Successful Swift test summary missing")
        return {"passed": passed, "skipped": skipped}

    result = {
        "tooling": {"passed": int(tooling[1])},
        "dotnet": {"passed": int(dotnet[1])},
        "swift": swift_tests("swift"),
        "live_integration": swift_tests("integration"),
    }
    if result["live_integration"]["skipped"]:
        raise ValueError("Live integration must not be skipped")
    required = {
        "recordRetryHistoryCorrectionAgainstRealHost",
        "diaryTextSaveReadAndReplayAgainstRealHost",
        "managedHostStopAndRestartPreserveState",
        "killedCorePreservesPendingReceiptOnRestart",
        "stoppingAttachedRuntimeLeavesExternalCoreRunning",
        "offlineMaintenanceRunnerRestoresProfileAndRefusesLiveWriter",
        "coordinatedOfflinePausePreservesWorkspacePendingAndRestartsOnFailure",
    }
    live_passed = set(
        re.findall(r"^.*✔ Test ([A-Za-z0-9_]+)\(\) passed after", contents["integration"], re.M)
    )
    if not required.issubset(live_passed):
        raise ValueError("Required lifecycle/backup integration evidence missing")
    backup_marker = "Offline backup smoke passed: writer/desktop locks, snapshot/verify/restore, receipt replay and corruption refusal."
    if backup_marker not in contents["backup"].splitlines():
        raise ValueError("Offline backup smoke evidence missing")
    result["required_live_cases"] = sorted(required)
    result["offline_backup"] = {
        "passed": True,
        "scope": "synthetic process roundtrip; not GUI/RPO qualification",
    }
    result["log_sha256"] = {
        name: hashlib.sha256(text.encode()).hexdigest() for name, text in original.items()
    }
    return result


def publish(output):
    """Read-only compatibility verifier for existing legacy releases; never creates or uploads assets."""
    value = config()
    sha = os.environ.get("GITHUB_SHA", "")
    if (
        os.environ.get("GITHUB_REF") != "refs/heads/main"
        or os.environ.get("GITHUB_REPOSITORY") != REPOSITORY
        or not re.fullmatch(r"[0-9a-f]{40}", sha)
    ):
        raise ValueError("Publishing is restricted to an exact main commit in the configured repository")
    evidence = json.loads((output / "evidence.json").read_text())
    if evidence["source_revision"] != sha or evidence["version"] != value["version"]:
        raise ValueError("Release evidence does not match main commit")
    if (
        evidence.get("format") != 2
        or evidence.get("delivery") != "main prerelease"
        or evidence.get("offline_backup", {}).get("passed") is not True
    ):
        raise ValueError("Candidate assets cannot be published; exact-main backup evidence required")
    if evidence.get("ui_acceptance") != manual_acceptance(required=True):
        raise ValueError("Release UI evidence does not match qualified source")
    expected = {
        f"LifeTracker-{value['version']}-macos-arm64.zip",
        "components.json",
        "TESTING.md",
        "evidence.json",
        "SHA256SUMS.txt",
    }
    if {p.name for p in output.iterdir()} != expected or any(
        p.is_symlink() or not p.is_file() for p in output.iterdir()
    ):
        raise ValueError("Unexpected release assets")
    seen = set()
    for line in (output / "SHA256SUMS.txt").read_text().splitlines():
        digest, name = line.split("  ", 1)
        if (
            name in seen
            or not re.fullmatch(r"[0-9a-f]{64}", digest)
            or Path(name).name != name
            or hashlib.sha256((output / name).read_bytes()).hexdigest() != digest
        ):
            raise ValueError("Release asset checksum mismatch")
        seen.add(name)
    if seen != expected - {"SHA256SUMS.txt"}:
        raise ValueError("Incomplete asset checksums")
    tag = "v" + value["version"]
    tag_ref = subprocess.run(
        ["gh", "api", f"repos/{REPOSITORY}/git/ref/tags/{tag}"], capture_output=True, text=True
    )
    if tag_ref.returncode == 0:
        target = json.loads(tag_ref.stdout)["object"]
        if target.get("type") != "commit" or target.get("sha") != sha:
            raise ValueError("Existing tag points elsewhere; tags are never moved")
    existing = subprocess.run(
        [
            "gh",
            "release",
            "view",
            tag,
            "--repo",
            REPOSITORY,
            "--json",
            "isDraft,isPrerelease,targetCommitish,assets",
        ],
        capture_output=True,
        text=True,
    )
    if existing.returncode == 0:
        release = json.loads(existing.stdout)
        if release["targetCommitish"] != sha:
            raise ValueError("Version already exists for another commit; increment the version")
        if release["isDraft"] and {a["name"] for a in release["assets"]} - expected:
            raise ValueError("Draft contains unexpected assets; refuse to publish")
        if not release["isDraft"]:
            if not release["isPrerelease"] or {a["name"] for a in release["assets"]} != expected:
                raise ValueError("Existing release channel/assets differ")
            with tempfile.TemporaryDirectory(prefix="lifetracker-release-verify-") as temporary:
                run(
                    "gh",
                    "release",
                    "download",
                    tag,
                    "--repo",
                    REPOSITORY,
                    "--pattern",
                    "evidence.json",
                    "--dir",
                    temporary,
                )
                previous = json.loads((Path(temporary) / "evidence.json").read_text())
                if previous["source_revision"] != sha or previous["version"] != value["version"]:
                    raise ValueError("Existing release evidence differs")
            print(f"https://github.com/{REPOSITORY}/releases/tag/{tag}")
            return
    raise ValueError("Legacy beta publication is retired; promote a tested candidate through CD")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest="command", required=True)
    actions.add_parser("check")
    args = parser.parse_args()
    if args.command == "check":
        config()
        print("Beta version and metadata are consistent.")


if __name__ == "__main__":
    main()
