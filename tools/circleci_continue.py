"""Load the host configuration from configs without duplicating it in CircleCI's entrypoint."""

import json
import os
import re
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def payload(environment):
    run_id = environment.get("LIFETRACKER_GITHUB_RUN_ID", "")
    key = environment.get("CIRCLE_CONTINUATION_KEY", "")
    if not re.fullmatch(
        r"(?:develop|codex/[A-Za-z0-9._/-]+|(?:release|hotfix)/[0-9][A-Za-z0-9._-]*)",
        environment.get("CIRCLE_BRANCH", ""),
    ):
        raise ValueError("Only an engineering branch may allocate this host")
    jobs = environment.get("LIFETRACKER_NATIVE_JOBS", "6")
    if jobs not in {str(value) for value in range(1, 7)}:
        raise ValueError("A host may serve between one and six native jobs")
    if not re.fullmatch(r"[1-9][0-9]+", run_id) or not key:
        raise ValueError("The setup job requires a run ID and a CircleCI continuation key")
    return {
        "continuation-key": key,
        "configuration": (ROOT / "configs/ci/circleci.yml").read_text(),
        "parameters": {"release_run_id": run_id, "host_jobs": int(jobs)},
    }


def main():
    request = urllib.request.Request(
        "https://circleci.com/api/v2/pipeline/continue",
        data=json.dumps(payload(os.environ)).encode(),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(request, timeout=30) as response:
        if response.status != 200:
            raise RuntimeError("CircleCI rejected the host configuration")
    print("Release host configuration accepted")


if __name__ == "__main__":
    main()
