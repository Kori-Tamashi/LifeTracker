#!/usr/bin/env python3
"""Stdlib-only bridge to pinned native BGE, preserving the existing encoder protocol."""

import argparse
import json
import math
import os
import urllib.request

from journal_embedding_server import serve


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class NativeEncoder:
    def __init__(self, port, token):
        if type(port) is not int or not 0 < port <= 65535 or not token.strip():
            raise ValueError("A loopback port and nonempty credential are required.")
        self.endpoint = f"http://127.0.0.1:{port}"
        self.token = token
        self.opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())

    def post(self, route, payload):
        request = urllib.request.Request(
            self.endpoint + route,
            data=json.dumps(payload, ensure_ascii=False).encode(),
            headers={"Content-Type": "application/json", "Authorization": "Bearer " + self.token},
        )
        with self.opener.open(request, timeout=5) as response:
            raw = response.read(4 * 1024 * 1024 + 1)
        if len(raw) > 4 * 1024 * 1024:
            raise ValueError("Native response exceeds the limit.")
        return json.loads(raw)

    def tokens(self, text):
        tokens = self.post("/tokenize", {"content": text, "add_special": True, "parse_special": True})[
            "tokens"
        ]
        if (
            not isinstance(tokens, list)
            or len(tokens) < 2
            or any(type(t) is not int or t < 0 for t in tokens)
            or tokens[0] != 0
            or tokens[-1] != 2
        ):
            raise ValueError("Unexpected BGE special tokens.")
        return tokens if len(tokens) <= 512 else tokens[:511] + [2]

    def __call__(self, texts):
        if (
            not isinstance(texts, list)
            or not 1 <= len(texts) <= 32
            or any(not isinstance(t, str) or not 0 < len(t) <= 20_000 for t in texts)
        ):
            raise ValueError("Expected one to 32 bounded texts.")
        inputs = [self.tokens(text) for text in texts]
        data = self.post("/v1/embeddings", {"input": inputs, "encoding_format": "float"})["data"]
        if not isinstance(data, list) or len(data) != len(texts):
            raise ValueError("Native vector count mismatch.")
        vectors = [None] * len(texts)
        for item in data:
            index, vector = item["index"], item["embedding"]
            if type(index) is not int or not 0 <= index < len(texts) or vectors[index] is not None:
                raise ValueError("Native vector identity mismatch.")
            if (
                not isinstance(vector, list)
                or len(vector) != 1024
                or any(type(v) not in (int, float) or not math.isfinite(v) for v in vector)
            ):
                raise ValueError("Expected 1024 finite components.")
            if abs(math.sqrt(math.fsum(v * v for v in vector)) - 1) > 1e-4:
                raise ValueError("Native vector is not L2 normalized.")
            vectors[index] = vector
        return vectors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--native-port", type=int, required=True)
    parser.add_argument("--port", type=int, default=0)
    args = parser.parse_args()
    token = os.environ["LIFETRACKER_EXPERIMENTAL_JOURNAL_ENCODER_TOKEN"]
    serve(args.port, token, NativeEncoder(args.native_port, token))


if __name__ == "__main__":
    main()
