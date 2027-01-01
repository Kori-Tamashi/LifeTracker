"""Conservative verdict-sequence score from pre-sampling API logprobs, never a truth probability."""

import math
import re


def probability_guard(response, raw, decision, minimum=0.9):
    native = response["choices"][0].get("logprobs")
    if not isinstance(native, dict):
        raise ValueError("Pre-sampling logprobs are required.")
    rows = native.get("content")
    if not isinstance(rows, list) or not rows:
        raise ValueError("Pre-sampling logprobs are required.")
    match = re.search(r'"supported"\s*:\s*(true|false)\s*}\s*$', raw)
    if match is None or (match.group(1) == "true") is not decision:
        raise ValueError("Cannot identify the strict boolean verdict span.")
    if response["choices"][0].get("finish_reason", "stop") != "stop":
        raise ValueError("Truncated or unfinished verdict response.")
    pieces = []
    for row in rows:
        if not isinstance(row, dict):
            raise ValueError("Invalid logprob token record.")
        encoded = row.get("bytes")
        if encoded is not None:
            if not isinstance(encoded, list) or any(
                type(value) is not int or not 0 <= value <= 255 for value in encoded
            ):
                raise ValueError("Invalid token bytes.")
            piece = bytes(encoded)
        else:
            piece = row.get("token")
            if not isinstance(piece, str):
                raise ValueError("Token text is required.")
        pieces.append(piece if isinstance(piece, bytes) else piece.encode("utf-8"))
    emitted_bytes = b"".join(pieces)
    emitted = emitted_bytes.decode("utf-8")
    offset, alignment = 0, "exact"
    if emitted != raw:
        for prefix, suffix in [("```json\n", "\n```"), ("```json\r\n", "\r\n```")]:
            if emitted == prefix + raw + suffix:
                offset, alignment = len(prefix.encode("utf-8")), "api_json_fence"
                break
        else:
            raise ValueError("Logprob tokens do not reconstruct the actual response.")
    start, end = (len(raw[:value].encode("utf-8")) + offset for value in match.span(1))
    cursor, selected = 0, []
    for row, piece in zip(rows, pieces, strict=True):
        if cursor < end and cursor + len(piece) > start:
            logprob = row.get("logprob")
            if type(logprob) not in (int, float) or not math.isfinite(logprob) or logprob > 0:
                raise ValueError("Missing or invalid pre-sampling verdict logprob.")
            selected.append(logprob)
        cursor += len(piece)
    if not selected:
        raise ValueError("No verdict probability evidence.")
    logprob = math.fsum(selected)
    probability = math.exp(logprob)
    return {
        "raw_judgment": decision,
        "judgment": decision and probability >= minimum,
        "observed_verdict_probability": probability,
        "verdict_logprob": logprob,
        "native_logprobs": native,
        "trace_alignment": alignment,
        "logprob_text": emitted,
    }
