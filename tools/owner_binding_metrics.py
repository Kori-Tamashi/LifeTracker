"""Binding-mode/source comparison alongside, never instead of, identity metrics."""

import collections
from types import SimpleNamespace

from grounded_extraction_metrics_v2 import coverage


def binding_signature(context, output):
    groups = {}
    catalogue = {s.ref: s for s in context.spans}
    for index, c in enumerate(output["claims"]):
        key = tuple(c[k] for k in ("action", "subject", "subject_ref", "episode_ref", "polarity", "modality"))
        if c["subject_ref"] is None or c["episode_ref"] is None:
            key += (index,)
        entry = groups.setdefault(key, {"claim": c, "modes": set(), "refs": set()})
        entry["modes"].add(c["owner_binding"]["mode"])
        entry["refs"].update(c["owner_binding"]["evidence_refs"])
    result = []
    for entry in groups.values():
        c = entry["claim"]
        source = SimpleNamespace(evidence=tuple(catalogue[ref] for ref in sorted(entry["refs"])))
        result.append(
            tuple(c[k] for k in ("action", "subject", "polarity", "modality"))
            + (
                c["subject_ref"] is None,
                c["episode_ref"] is None,
                tuple(sorted(entry["modes"])),
                coverage(source),
            )
        )
    return collections.Counter(result)


def binding_exact(context, expected, actual):
    return binding_signature(context, expected) == binding_signature(context, actual)
