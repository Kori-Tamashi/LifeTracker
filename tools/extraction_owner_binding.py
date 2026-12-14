"""Research-only owner-binding assertions; structure never verifies semantic identity."""

import collections
from dataclasses import dataclass, field

from extraction_grounding import SourceContext, normalize


@dataclass(frozen=True)
class BindingAssertion:
    claim_index: int
    mode: str
    evidence_refs: tuple[str, ...]
    semantic_verified: bool = field(default=False, init=False)
    review_required: bool = field(default=True, init=False)


@dataclass(frozen=True)
class OwnerBindingBatch:
    context: SourceContext
    proposals: tuple
    assertions: tuple[BindingAssertion, ...]


def normalize_owner_binding(context, output):
    if not isinstance(output, dict) or set(output) != {"request_id", "revision", "claims"}:
        raise ValueError("Invalid owner-binding envelope")
    if not isinstance(output["claims"], list):
        raise ValueError("Invalid owner-binding claims")
    catalogue = {span.ref for span in context.spans}
    claims, assertions = [], []
    for index, claim in enumerate(output["claims"]):
        if not isinstance(claim, dict) or "owner_binding" not in claim:
            raise ValueError("Missing owner-binding assertion")
        binding = claim["owner_binding"]
        if not isinstance(binding, dict) or set(binding) != {"mode", "evidence_refs"}:
            raise ValueError("Invalid owner-binding fields")
        mode, refs = binding["mode"], binding["evidence_refs"]
        if (
            not isinstance(refs, list)
            or not all(isinstance(ref, str) for ref in refs)
            or len(set(refs)) != len(refs)
            or any(ref not in catalogue for ref in refs)
        ):
            raise ValueError("Invalid owner-binding evidence refs")
        subject = claim.get("subject")
        if subject == "owner":
            if mode not in ("first_person", "self_identification") or not refs:
                raise ValueError("Owner requires an explicit proposed binding")
        elif subject == "other":
            if mode != "not_owner" or refs:
                raise ValueError("Other subject cannot carry owner proof")
        elif subject == "unknown":
            if mode != "unresolved" or refs:
                raise ValueError("Unknown owner binding must remain unresolved")
        else:
            raise ValueError("Invalid binding subject")
        claims.append({k: v for k, v in claim.items() if k != "owner_binding"})
        assertions.append(BindingAssertion(index, mode, tuple(refs)))
    proposals = normalize(
        context, {"request_id": output["request_id"], "revision": output["revision"], "claims": claims}
    )
    return OwnerBindingBatch(context, proposals, tuple(assertions))


def owner_dispositions(expected, actual):
    def key(p):
        return (p.action, p.polarity, p.modality)

    expected_owner = collections.Counter(key(p) for p in expected if p.subject == "owner")
    actual_owner = collections.Counter(key(p) for p in actual if p.subject == "owner")
    expected_resolved = collections.Counter(key(p) for p in expected if not p.identity_unresolved)
    actual_unresolved = collections.Counter(key(p) for p in actual if p.identity_unresolved)
    return {
        "unsupported_owner_labels": sum((actual_owner - expected_owner).values()),
        "unresolved_subjects": sum(p.subject_ref is None for p in actual),
        "unresolved_episodes": sum(p.episode_ref is None for p in actual),
        "conservative_unknown_label_matches": sum((expected_resolved & actual_unresolved).values()),
    }
