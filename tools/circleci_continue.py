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
    if environment.get("CIRCLE_BRANCH") != "release/0.1.0-beta.4":
        raise ValueError("Only the beta.4 release host may be continued")
    if not re.fullmatch(r"[1-9][0-9]+", run_id) or not key:
        raise ValueError("The setup job requires a run ID and a CircleCI continuation key")
    return {
        "continuation-key": key,
        "configuration": (ROOT / "configs/ci/circleci.yml").read_text(),
        "parameters": {"release_run_id": run_id},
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
