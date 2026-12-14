"""Bounded structural relation metrics; aliases are local names, never ground truth."""

import collections
import itertools

MAX_GRAPH_CLAIMS = 6


def label(proposal):
    return (proposal.action, proposal.subject, proposal.polarity, proposal.modality)


def coverage(proposal):
    ranges = sorted((s.start, s.start + s.length) for s in proposal.evidence)
    merged = []
    for start, end in ranges:
        if merged and start <= merged[-1][1]:
            merged[-1] = (merged[-1][0], max(end, merged[-1][1]))
        else:
            merged.append((start, end))
    return tuple(merged)


def relation(left, right):
    return -1 if left is None or right is None else int(left == right)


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
            (relation(a.subject_ref, b.subject_ref), relation(a.episode_ref, b.episode_ref))
            for a, b in itertools.combinations(order, 2)
        )
        candidates.append((nodes, edges))
    return min(candidates)


def compare(expected, actual):
    e, a = collections.Counter(map(label, expected)), collections.Counter(map(label, actual))
    tp = sum((e & a).values())
    result = {
        "tp": tp,
        "fp": sum(a.values()) - tp,
        "fn": sum(e.values()) - tp,
        "identity_unresolved": sum(p.identity_unresolved for p in actual),
        "graph_comparable": max(len(expected), len(actual)) <= MAX_GRAPH_CLAIMS,
    }
    for name, anchored in (("relations_exact", False), ("anchored_exact", True)):
        result[name] = result["graph_comparable"] and canonical_graph(expected, anchored) == canonical_graph(
            actual, anchored
        )
    return result
