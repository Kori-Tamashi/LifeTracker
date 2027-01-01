#!/usr/bin/env python3
"""Pinned historical Torch reference, used only in a disposable comparison process."""

import argparse
import json
from pathlib import Path

from journal_embedding_server import load_encoder


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--inputs", type=Path, required=True)
    parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    if args.report.exists():
        parser.error("Do not replace reference evidence.")
    texts = json.loads(args.inputs.read_text())["texts"]
    encode = load_encoder(args.model)
    from transformers import AutoTokenizer

    tokenizer = AutoTokenizer.from_pretrained(args.model, local_files_only=True, trust_remote_code=False)
    vectors = []
    for start in range(0, len(texts), 8):
        vectors.extend(encode(texts[start : start + 8]))
    report = {
        "tokens": tokenizer(texts, padding=False, truncation=True, max_length=512)["input_ids"],
        "vectors": vectors,
    }
    with args.report.open("x") as output:
        json.dump(report, output, ensure_ascii=False, separators=(",", ":"))
        output.write("\n")


if __name__ == "__main__":
    main()
