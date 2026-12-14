"""Version 2: subject-scoped episodes and source-position whitespace coverage."""

import itertools

from grounded_extraction_metrics import MAX_GRAPH_CLAIMS, label, relation
from grounded_extraction_metrics import compare as compare_v1

METRIC_VERSION = "grounded-relations-v2"


def coverage(proposal):
    ranges = []
    for span in proposal.evidence:
        offset = span.start
        for character in span.quote:
            width = len(character.encode("utf-16-le")) // 2
            if not character.isspace():
                ranges.append((offset, offset + width))
            offset += width
    merged = []
    for start, end in sorted(ranges):
        if merged and start <= merged[-1][1]:
            merged[-1] = (merged[-1][0], max(end, merged[-1][1]))
        else:
            merged.append((start, end))
    return tuple(merged)


def episode_relation(a, b):
    person = relation(a.subject_ref, b.subject_ref)
    if person == -1:
        return -1
    if person == 0:
        return 0
    return relation(a.episode_ref, b.episode_ref)


def canonical_graph(proposals, anchored=False):
    if len(proposals) > MAX_GRAPH_CLAIMS:
        raise ValueError("Relation graph exceeds bounded exact comparison")
    candidates = []
    for order in itertools.permutations(proposals):
        nodes = tuple(
            label(p) + (p.subject_ref is None, p.episode_ref is None) + ((coverage(p),) if anchored else ())
            for p in order
        )
        edges = tuple(
            (relation(a.subject_ref, b.subject_ref), episode_relation(a, b))
            for a, b in itertools.combinations(order, 2)
        )
        candidates.append((nodes, edges))
    return min(candidates)


def compare(expected, actual):
    result = compare_v1(expected, actual)
    for name, anchored in (("relations_exact", False), ("anchored_exact", True)):
        result[name] = result["graph_comparable"] and canonical_graph(expected, anchored) == canonical_graph(
            actual, anchored
        )
    return result
