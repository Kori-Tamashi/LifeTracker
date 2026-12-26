"""Serve a bounded release run on a CircleCI Free macOS VM, keeping GitHub's gates."""

import contextlib
import hashlib
import os
import platform
import re
import shutil
import signal
import subprocess
import tarfile
import tempfile
import time
import urllib.request
from pathlib import Path

REPOSITORY = "Kori-Tamashi/LifeTracker"
VERSION = "2.339.1"
SHA256 = "7858ee3f0b31047857e4d2a5ab1858ac57dc585152033cc3c806434376826962"
URL = f"https://github.com/actions/runner/releases/download/v{VERSION}/actions-runner-osx-arm64-{VERSION}.tar.gz"
MAX_SECONDS = 60 * 60
MAX_JOBS = 13  # Six source checks, six product checks and one promotion.
TOKEN = "LIFETRACKER_RUNNER_REGISTRATION_TOKEN"


def settings(environment):
    run_id = environment.get("LIFETRACKER_GITHUB_RUN_ID", "")
    token = environment.get(TOKEN, "")
    if environment.get("CIRCLECI") != "true":
        raise ValueError("This launcher runs only inside the approved CircleCI host job")
    if environment.get("CIRCLE_BRANCH") != "release/0.1.0-beta.4":
        raise ValueError("Only the beta.4 release branch may allocate this host")
    if not re.fullmatch(r"[1-9][0-9]+", run_id) or not token.strip():
        raise ValueError("A GitHub run ID and a fresh masked registration token are required")
    if platform.system() != "Darwin" or platform.machine() != "arm64":
        raise ValueError("Native Apple Silicon macOS is required")
    return run_id, token


def child_environment(environment):
    return {
        key: value
        for key, value in environment.items()
        if key not in {TOKEN, "GH_TOKEN", "GITHUB_TOKEN", "CIRCLE_TOKEN", "BASH_ENV", "ENV"}
    }


def verify_archive(path):
    with path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    if digest != SHA256:
        raise ValueError("GitHub runner archive checksum mismatch")


def serve(directory, environment, deadline):
    with subprocess.Popen(
        [str(directory / "run.sh")], cwd=directory, env=environment, start_new_session=True
    ) as process:
        try:
            while process.poll() is None:
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise TimeoutError("The release host reached its 60-minute deadline")
                print("Waiting for or executing the assigned GitHub release job", flush=True)
                try:
                    process.wait(timeout=min(30, remaining))
                except subprocess.TimeoutExpired:
                    continue
            if process.returncode:
                raise RuntimeError("The GitHub runner stopped unsuccessfully; inspect its job logs")
        finally:
            if process.poll() is None:
                os.killpg(process.pid, signal.SIGTERM)
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    os.killpg(process.pid, signal.SIGKILL)
                    process.wait()


@contextlib.contextmanager
def job_directory(root):
    """Keep compiled absolute paths stable while isolating consecutive jobs."""
    directory = root / "runner"
    directory.mkdir()
    try:
        yield directory
    finally:
        shutil.rmtree(directory)


def main():
    run_id, token = settings(os.environ)
    environment = child_environment(os.environ)
    environment["AGENT_TOOLSDIRECTORY"] = str(Path.home().parent / "runner" / "hostedtoolcache")
    deadline = time.monotonic() + MAX_SECONDS
    with tempfile.TemporaryDirectory(prefix="lifetracker-release-host-") as temporary:
        root = Path(temporary)
        archive = root / "runner.tar.gz"
        urllib.request.urlretrieve(URL, archive)
        verify_archive(archive)
        for number in range(1, MAX_JOBS + 1):
            if deadline - time.monotonic() <= 60:
                raise TimeoutError("Insufficient time to register another release job")
            with job_directory(root) as directory:
                with tarfile.open(archive) as package:
                    package.extractall(directory, filter="data")
                command = [
                    str(directory / "config.sh"),
                    "--unattended",
                    "--ephemeral",
                    "--url",
                    f"https://github.com/{REPOSITORY}",
                    "--token",
                    token,
                    "--name",
                    f"lifetracker-beta4-{run_id}-{number}",
                    "--labels",
                    f"lifetracker-beta4-{run_id},lifetracker-beta4-main",
                    "--work",
                    "_work",
                ]
                result = subprocess.run(
                    command, cwd=directory, env=environment, capture_output=True, timeout=60
                )
                if result.returncode:
                    raise RuntimeError("Runner registration failed; request a fresh registration token")
                print(f"Serving native release job {number}/{MAX_JOBS}", flush=True)
                serve(directory, environment, deadline)


if __name__ == "__main__":
    main()
