"""Research-only grounding contract; never authorizes persistence or rewards."""

import re
from dataclasses import dataclass, field

ACTIONS = {"walk", "exercise", "alcohol", "sleep_before_midnight"}
POLARITIES = {"affirmed", "negated", "uncertain"}
MODALITIES = {"reported_occurrence", "intention", "hypothetical", "question", "fiction"}


@dataclass(frozen=True)
class SourceSpan:
    ref: str
    start: int
    length: int
    quote: str


@dataclass(frozen=True)
class SourceContext:
    request_id: str
    revision: int
    spans: tuple[SourceSpan, ...]

    @classmethod
    def from_utf16(cls, request_id, revision, text, boundaries):
        if not isinstance(request_id, str) or not request_id.strip():
            raise ValueError("Missing request fence")
        if type(revision) is not int or revision < 1:
            raise ValueError("Invalid revision")
        encoded = text.encode("utf-16-le")
        spans = []
        seen = set()
        for start, length in boundaries:
            if (
                type(start) is not int
                or type(length) is not int
                or start < 0
                or length < 1
                or start + length > len(encoded) // 2
                or (start, length) in seen
            ):
                raise ValueError("Invalid source boundaries")
            try:
                quote = encoded[start * 2 : (start + length) * 2].decode("utf-16-le")
            except UnicodeDecodeError as error:
                raise ValueError("Source boundary splits a surrogate pair") from error
            if not quote.strip():
                raise ValueError("Empty evidence")
            seen.add((start, length))
            spans.append(SourceSpan(f"span-{len(spans) + 1}", start, length, quote))
        if not spans:
            raise ValueError("Empty source catalogue")
        return cls(request_id, revision, tuple(spans))


@dataclass(frozen=True)
class GroundedProposal:
    action: str
    subject: str
    subject_ref: str | None
    episode_ref: str | None
    polarity: str
    modality: str
    evidence: tuple[SourceSpan, ...]
    identity_unresolved: bool
    review_required: bool = field(default=True, init=False)


def normalize(context, output):
    """Validate one fenced proposal; aliases express model assertions, not verified identity."""
    if not isinstance(output, dict) or set(output) != {"request_id", "revision", "claims"}:
        raise ValueError("Invalid proposal envelope")
    if (
        output["request_id"] != context.request_id
        or type(output["revision"]) is not int
        or output["revision"] != context.revision
    ):
        raise ValueError("Stale or foreign proposal")
    if not isinstance(output["claims"], list):
        raise ValueError("Invalid claims collection")
    catalogue = {span.ref: span for span in context.spans}
    groups = []
    by_identity = {}
    polarities = {}
    fields = {"action", "subject", "subject_ref", "episode_ref", "polarity", "modality", "evidence_refs"}
    for claim in output["claims"]:
        if not isinstance(claim, dict) or set(claim) != fields:
            raise ValueError("Invalid claim fields")
        action, subject, polarity, modality = (
            claim[k] for k in ("action", "subject", "polarity", "modality")
        )
        if (
            not all(isinstance(v, str) for v in (action, subject, polarity, modality))
            or action not in ACTIONS
            or subject not in {"owner", "other", "unknown"}
            or polarity not in POLARITIES
            or modality not in MODALITIES
        ):
            raise ValueError("Invalid claim labels")
        person, episode = claim["subject_ref"], claim["episode_ref"]
        if subject == "owner" and person != "owner":
            raise ValueError("Owner must use the scoped owner alias")
        if subject == "unknown" and person is not None:
            raise ValueError("Unknown subject cannot invent identity")
        if (
            subject == "other"
            and person is not None
            and (not isinstance(person, str) or not re.fullmatch(r"person-[1-9][0-9]*", person))
        ):
            raise ValueError("Invalid local person alias")
        if episode is not None and (
            not isinstance(episode, str) or not re.fullmatch(r"episode-[1-9][0-9]*", episode)
        ):
            raise ValueError("Invalid local episode alias")
        refs = claim["evidence_refs"]
        if (
            not isinstance(refs, list)
            or not refs
            or not all(isinstance(ref, str) for ref in refs)
            or len(set(refs)) != len(refs)
            or any(ref not in catalogue for ref in refs)
        ):
            raise ValueError("Unknown or repeated evidence ref")
        evidence = tuple(catalogue[ref] for ref in refs)
        unresolved = person is None or episode is None
        key = (action, subject, person, episode, modality)
        if not unresolved and key in polarities and polarities[key] != polarity:
            raise ValueError("Conflicting polarity for one explicit occurrence")
        if not unresolved:
            polarities[key] = polarity
        key += (polarity,)
        if not unresolved and key in by_identity:
            index = by_identity[key]
            previous = groups[index]
            evidence = tuple(dict.fromkeys(previous.evidence + evidence))
            groups[index] = GroundedProposal(
                action, subject, person, episode, polarity, modality, evidence, False
            )
        else:
            if not unresolved:
                by_identity[key] = len(groups)
            groups.append(
                GroundedProposal(action, subject, person, episode, polarity, modality, evidence, unresolved)
            )
    return tuple(groups)
