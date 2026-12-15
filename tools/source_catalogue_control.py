"""Lossless mechanical partition and explicit reference remapping for input controls."""

import copy
from types import SimpleNamespace

from extraction_grounding import SourceContext
from grounded_extraction_metrics_v2 import coverage


def line_catalogue(request_id, revision, text):
    if not isinstance(text, str) or not text.strip():
        raise ValueError("Source text must be nonempty")
    starts = []
    offset = 0
    for line in text.splitlines(keepends=True):
        if line.strip():
            starts.append(offset)
        offset += len(line.encode("utf-16-le")) // 2
    starts[0] = 0  # Leading whitespace belongs to the first nonempty partition.
    ends = starts[1:] + [offset]
    context = SourceContext.from_utf16(request_id, revision, text, [(a, b - a) for a, b in zip(starts, ends)])
    if "".join(span.quote for span in context.spans) != text:
        raise ValueError("Source partition is not lossless")
    return context


def source_coverage(spans):
    return coverage(SimpleNamespace(evidence=tuple(spans)))


def remap_refs(original, partitioned, refs):
    old = {s.ref: s for s in original.spans}
    wanted = source_coverage(old[ref] for ref in refs)
    selected = []
    for span in partitioned.spans:
        intervals = source_coverage([span])
        if any(max(a, c) < min(b, d) for a, b in wanted for c, d in intervals):
            selected.append(span)
    if source_coverage(selected) != wanted:
        raise ValueError("Reference remap cannot preserve non-whitespace UTF-16 coverage")
    return [s.ref for s in selected]


def remap_claims(original, partitioned, claims):
    result = copy.deepcopy(claims)
    for claim in result:
        claim["evidence_refs"] = remap_refs(original, partitioned, claim["evidence_refs"])
        if "owner_binding" in claim:
            claim["owner_binding"]["evidence_refs"] = remap_refs(
                original, partitioned, claim["owner_binding"]["evidence_refs"]
            )
    return result
