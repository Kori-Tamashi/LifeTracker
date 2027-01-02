"""Pure source-contract builders; never infer authorship or decide entailment."""

from evidence_judgment import evidence_response_format


def canonical_sources(sources):
    if not isinstance(sources, list) or not sources:
        raise ValueError("Nonempty authoritative sources required.")
    records = []
    seen = set()
    for source in sources:
        if not isinstance(source, dict):
            raise ValueError("Source object required.")
        identity, quote = source.get("source_id"), source.get("quote")
        if not isinstance(identity, str) or not identity.strip() or identity in seen:
            raise ValueError("Source IDs must be nonempty and unique.")
        if not isinstance(quote, str) or not quote.strip():
            raise ValueError("Nonempty exact quote required.")
        seen.add(identity)
        records.append({"source_id": identity, "quote": quote})
    return records


def canonical_evidence_response_format(sources, criterion="entailment"):
    if criterion not in ("entailment", "answer"):
        raise ValueError("Unknown evaluation criterion.")
    response = evidence_response_format()
    schema = response["json_schema"]["schema"]
    schema["properties"]["evidence"] = {"const": canonical_sources(sources)}
    if criterion == "entailment":
        schema["properties"]["question_gap"] = {"const": "none"}
    response["json_schema"]["name"] = "canonical_evidence_v1"
    return response


def source_provenance(sources):
    records = canonical_sources(sources)
    contexts = []
    for record, source in zip(records, sources, strict=True):
        subject = source.get("subject")
        speaker = source.get("message_speaker")
        if subject is None:
            subject = "Unknown"
        if speaker is None:
            speaker = "Unknown"
        if subject not in ("Owner", "OtherPerson", "Unknown"):
            raise ValueError("Unknown claim subject.")
        if speaker not in ("Owner", "Assistant", "Unknown"):
            raise ValueError("Unknown message speaker.")
        context = {
            "source_id": record["source_id"],
            "claim_subject": subject,
            "message_speaker": speaker,
            "quote_scope": "unknown",
        }
        full = source.get("full_message_text")
        if full is not None:
            if not isinstance(full, str) or record["quote"] not in full:
                raise ValueError("Quote does not match the supplied full message.")
            context["quote_scope"] = "full_message" if full == record["quote"] else "excerpt"
            context["full_message_text"] = full
        contexts.append(context)
    return contexts
