#!/usr/bin/env python3
"""Promote an attested CI artifact without building. Public releases contain one user ZIP."""

import argparse
import hashlib
import json
import os
import re
import stat
import subprocess
import tempfile
import zipfile
from pathlib import Path, PurePosixPath

from beta_release import config, manual_acceptance
from package_macos import MANIFEST, verify
from publish_product import REPOSITORY, digest, generate, git

ROOT = Path(__file__).resolve().parents[1]


def gh(path, method="GET", body=None):
    command = ["gh", "api", path, "--method", method]
    with tempfile.TemporaryDirectory(prefix="lifetracker-github-") as temporary:
        if body is not None:
            payload = Path(temporary) / "payload.json"
            payload.write_text(json.dumps(body))
            command += ["--input", str(payload)]
        result = subprocess.check_output(command, text=True)
    return json.loads(result) if result.strip() else None


def clean_source():
    if git("status", "--porcelain").strip():
        raise ValueError("Delivery requires an unchanged committed checkout")
    return git("rev-parse", "HEAD").strip()


def seal(app, output):
    revision = clean_source()
    verify(app)
    value = config()
    package = json.loads((app / MANIFEST).read_text())
    if (
        package["source_revision"] != revision
        or package["working_tree_dirty"]
        or package["release_version"] != value["version"]
    ):
        raise ValueError("Application must be the exact clean source under CI")
    output.mkdir(parents=True, exist_ok=False)
    archive = output / f"LifeTracker-{value['version']}-macos-arm64.zip"
    with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED) as bundle:
        for path in sorted(app.rglob("*")):
            if path.is_symlink():
                raise ValueError("Unexpected application link")
            if path.is_file():
                bundle.write(path, "LifeTracker.app/" + path.relative_to(app).as_posix())
        instructions = (ROOT / "docs/user/getting-started.md").read_text()
        if package.get("requires_runtime") is None:
            instructions = (
                "\n".join(
                    "В этой сборке локальный сервис и .NET runtime включены в приложение; отдельная установка .NET не нужна."
                    if line.startswith("В опубликованной beta.2")
                    else line
                    for line in instructions.splitlines()
                )
                + "\n"
            )
        bundle.writestr("README.md", instructions)
    record = {
        "format": 1,
        "source_revision": revision,
        "source_tree": git("rev-parse", "HEAD^{tree}").strip(),
        "ci_run_id": os.environ["CI_RUN_ID"],
        "native_run_id": os.environ["GITHUB_RUN_ID"],
        "native_run_attempt": int(os.environ["GITHUB_RUN_ATTEMPT"]),
        "ci_run_attempt": int(os.environ["CI_RUN_ATTEMPT"]),
        "version": value["version"],
        "archive": archive.name,
        "archive_sha256": hashlib.sha256(archive.read_bytes()).hexdigest(),
        "product_sha256": digest(generate("HEAD")),
    }
    (output / "provenance.json").write_text(json.dumps(record, indent=2) + "\n")


def verify_candidate(directory, revision, run_id):
    record = json.loads((directory / "provenance.json").read_text())
    if (
        record["format"] != 1
        or record["source_revision"] != revision
        or str(record["ci_run_id"]) != str(run_id)
    ):
        raise ValueError("Candidate provenance does not match the selected CI/source")
    if record["source_tree"] != git("rev-parse", "HEAD^{tree}").strip() or record["product_sha256"] != digest(
        generate("HEAD")
    ):
        raise ValueError("Candidate product source differs from the tested source")
    name = record["archive"]
    if (
        name != f"LifeTracker-{config()['version']}-macos-arm64.zip"
        or record["version"] != config()["version"]
    ):
        raise ValueError("Candidate version/name mismatch")
    archive = directory / name
    if hashlib.sha256(archive.read_bytes()).hexdigest() != record["archive_sha256"]:
        raise ValueError("Candidate bytes have changed")
    if {p.name for p in directory.iterdir()} != {"provenance.json", name}:
        raise ValueError("Unexpected candidate assets")
    with tempfile.TemporaryDirectory(prefix="lifetracker-candidate-") as temporary:
        root = Path(temporary)
        with zipfile.ZipFile(archive) as bundle:
            entries = bundle.infolist()
            if (
                len(entries) != len({info.filename for info in entries})
                or sum(info.file_size for info in entries) > 1024**3
            ):
                raise ValueError("Invalid candidate archive")
            for info in entries:
                path = PurePosixPath(info.filename)
                mode = info.external_attr >> 16
                if path.is_absolute() or ".." in path.parts or "\\" in info.filename or stat.S_ISLNK(mode):
                    raise ValueError("Unsafe candidate entry")
                if path.parts[0] != "LifeTracker.app" and info.filename != "README.md":
                    raise ValueError("Candidate contains non-user material")
                bundle.extract(info, root)
                target = root / info.filename
                if target.is_file():
                    target.chmod(mode & 0o777)
        verify(root / "LifeTracker.app")
        package = json.loads((root / "LifeTracker.app" / MANIFEST).read_text())
        if (
            package["source_revision"] != revision
            or package["working_tree_dirty"]
            or package["release_version"] != record["version"]
        ):
            raise ValueError("Archived application provenance mismatch")
    return record, archive


def require_ci(run_id, revision, attempt, mode="showcase"):
    run = gh(f"repos/{REPOSITORY}/actions/runs/{run_id}")
    branch = run["head_branch"]
    allowed = (
        branch == "develop"
        if mode == "showcase"
        else (
            mode == "release"
            and branch in {f"release/{config()['version']}", f"hotfix/{config()['version']}"}
        )
    )
    if (
        not allowed
        or run["status"] != "completed"
        or run["conclusion"] != "success"
        or run["head_sha"] != revision
        or run["head_repository"]["full_name"] != REPOSITORY
        or run["event"] not in {"push", "workflow_dispatch"}
        or run["path"] != ".github/workflows/ci.yml"
        or run["run_attempt"] != attempt
    ):
        raise ValueError(
            "CI provenance is unsuccessful, stale, foreign, or not eligible for this promotion mode"
        )
    jobs = gh(f"repos/{REPOSITORY}/actions/runs/{run_id}/attempts/{attempt}/jobs?per_page=100")["jobs"]
    required = {
        "lint": 1,
        "build": 1,
        "unit": 1,
        "integration": 1,
        "e2e": 1,
        "critical-mutations": 1,
        "ci-gate": 1,
    }
    for name, count in required.items():
        selected = [job for job in jobs if job["name"] == name or job["name"].startswith(name + " (")]
        if len(selected) != count or any(job["conclusion"] != "success" for job in selected):
            raise ValueError("Required CI jobs did not succeed: " + name)
    git("merge-base", "--is-ancestor", revision, f"origin/{branch}")
    if mode == "release" and git("rev-parse", f"origin/{branch}").strip() != revision:
        raise ValueError("Release branch advanced beyond the selected CI; qualify its current head")


def require_stable_workflows(files, entries):
    previous = {
        item["path"]: item["sha"]
        for item in entries
        if item["path"].startswith(".github/workflows/") and item["type"] == "blob"
    }
    expected = {
        name: hashlib.sha1(b"blob " + str(len(content)).encode() + b"\0" + content).hexdigest()
        for name, content in files.items()
        if name.startswith(".github/workflows/")
    }
    if expected != previous:
        raise ValueError(
            "Workflow entrypoints changed; bootstrap or pipeline upgrade requires a "
            "workflow-authorized publication before standard CD can run"
        )


def publish_tree(files, revision):
    parent = gh(f"repos/{REPOSITORY}/git/ref/heads/main")["object"]["sha"]
    previous = gh(f"repos/{REPOSITORY}/git/commits/{parent}")
    previous_tree = gh(f"repos/{REPOSITORY}/git/trees/{previous['tree']['sha']}?recursive=1")
    if previous_tree.get("truncated"):
        raise ValueError("Cannot verify complete current product tree")
    require_stable_workflows(files, previous_tree["tree"])
    # Existing source blobs are already reachable on GitHub; generated text uses create-tree content.
    source = git("ls-tree", "-r", "HEAD").splitlines()
    known = {line.split()[2] for line in source}
    entries = []
    for name, content in sorted(files.items()):
        blob = hashlib.sha1(b"blob " + str(len(content)).encode() + b"\0" + content).hexdigest()
        entry = {"path": name, "mode": "100644", "type": "blob"}
        if blob in known:
            entry["sha"] = blob
        else:
            entry["content"] = content.decode("utf-8")
        entries.append(entry)
    tree = gh(f"repos/{REPOSITORY}/git/trees", "POST", {"tree": entries})["sha"]
    if previous["tree"]["sha"] == tree:
        return parent
    commit = gh(
        f"repos/{REPOSITORY}/git/commits",
        "POST",
        {
            "message": "🌿 Publish tested product source\n\nEngineering source: " + revision,
            "tree": tree,
            "parents": [parent],
        },
    )["sha"]
    if gh(f"repos/{REPOSITORY}/git/ref/heads/main")["object"]["sha"] != parent:
        raise ValueError("main changed while preparing publication; retry from current state")
    gh(f"repos/{REPOSITORY}/git/refs/heads/main", "PATCH", {"sha": commit, "force": False})
    return commit


def require_native_attempt(record):
    if str(record.get("native_run_id")) != os.environ.get("GITHUB_RUN_ID") or str(
        record.get("native_run_attempt")
    ) != os.environ.get("GITHUB_RUN_ATTEMPT"):
        raise ValueError("Candidate must be qualified in this CD run and attempt")


def promote(candidate, mode):
    if os.environ.get("GITHUB_REPOSITORY") != REPOSITORY:
        raise ValueError("Promotion is only enabled in the product repository")
    if not (ROOT / "configs/delivery/bootstrap.json").is_file():
        raise ValueError("Pin the qualified workflow revision before operational publication")
    revision = clean_source()
    run_id = os.environ["CI_RUN_ID"]
    if not re.fullmatch(r"[0-9]+", run_id):
        raise ValueError("Invalid CI run identifier")
    record, archive = verify_candidate(candidate, revision, run_id)
    require_native_attempt(record)
    require_ci(run_id, revision, record["ci_run_attempt"], mode)
    value = config()
    tag = "v" + value["version"]
    notes = None
    if mode == "release":
        manual_acceptance(required=True)
        notes = (ROOT / value["notes"]).read_text().strip()
        if not notes or len(notes) > 1200:
            raise ValueError(
                "Release notes must be concise (1–1200 characters); user instructions belong in the ZIP"
            )
        # A tag or a published release is immutable. Never replace beta.2 or reuse its name.
        existing = subprocess.run(
            ["gh", "api", f"repos/{REPOSITORY}/git/ref/tags/{tag}"], capture_output=True, text=True
        )
        if existing.returncode == 0:
            raise ValueError("Release tag already exists; increment version instead of replacing it")
        if "404" not in existing.stderr:
            raise ValueError("Cannot verify that the release tag is unused")
    product_commit = publish_tree(generate("HEAD"), revision)
    if mode == "release":
        release = gh(
            f"repos/{REPOSITORY}/releases",
            "POST",
            {
                "tag_name": tag,
                "target_commitish": product_commit,
                "name": "🌿 LifeTracker " + value["version"],
                "body": notes,
                "draft": True,
                "prerelease": True,
            },
        )
        subprocess.run(["gh", "release", "upload", tag, str(archive), "--repo", REPOSITORY], check=True)
        gh(f"repos/{REPOSITORY}/releases/{release['id']}", "PATCH", {"draft": False})
    print("Product promotion completed: " + product_commit)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    sealing = commands.add_parser("seal")
    sealing.add_argument("--app", required=True, type=Path)
    sealing.add_argument("--output", required=True, type=Path)
    promotion = commands.add_parser("promote")
    promotion.add_argument("--candidate", required=True, type=Path)
    promotion.add_argument("--mode", required=True, choices=["showcase", "release"])
    args = parser.parse_args()
    if args.command == "seal":
        seal(args.app.resolve(), args.output.resolve())
    else:
        promote(args.candidate.resolve(), args.mode)


if __name__ == "__main__":
    raise SystemExit(main())
