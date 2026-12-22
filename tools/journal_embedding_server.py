#!/usr/bin/env python3
"""Serve pinned BGE-M3 embeddings for local journal development."""

import argparse
import hashlib
import hmac
import json
import os
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from socketserver import TCPServer

WEIGHTS_SHA256 = "b5e0ce3470abf5ef3831aa1bd5553b486803e83251590ab7ff35a117cf6aad38"
TOKENIZER_SHA256 = "21106b6d7dab2952c1d496fb21d5dc9db75c28ed361a05f5020bbba27810dd08"
MAX_BATCH_SIZE = 32
MAX_TEXT_SCALARS = 20_000
# UTF-16 surrogate pairs may occupy twelve bytes in escaped JSON.
MAX_REQUEST_BYTES = MAX_BATCH_SIZE * MAX_TEXT_SCALARS * 12 + 1024


def load_encoder(directory):
    os.environ["HF_HUB_OFFLINE"] = "1"
    os.environ["TRANSFORMERS_OFFLINE"] = "1"
    import torch
    from transformers import AutoModel, AutoTokenizer

    for name, expected in (("pytorch_model.bin", WEIGHTS_SHA256), ("tokenizer.json", TOKENIZER_SHA256)):
        with (directory / name).open("rb") as file:
            if hashlib.file_digest(file, "sha256").hexdigest() != expected:
                raise ValueError(f"Unexpected SHA-256 for {name}")
    torch.set_num_threads(4)
    tokenizer = AutoTokenizer.from_pretrained(directory, local_files_only=True, trust_remote_code=False)
    model = AutoModel.from_pretrained(
        directory, local_files_only=True, trust_remote_code=False, weights_only=True, use_safetensors=False
    ).eval()

    @torch.inference_mode()
    def encode(texts):
        batch = tokenizer(texts, padding=True, truncation=True, max_length=512, return_tensors="pt")
        vectors = model(**batch).last_hidden_state[:, 0]
        return torch.nn.functional.normalize(vectors, dim=1).tolist()

    return encode


class LoopbackEmbeddingServer(HTTPServer):
    def server_bind(self):
        # HTTPServer performs a reverse DNS lookup for the server name.
        TCPServer.server_bind(self)
        self.server_name, self.server_port = self.server_address


def serve(port, token, encode):
    authorization = ("Bearer " + token).encode()

    class Handler(BaseHTTPRequestHandler):
        def setup(self):
            self.request.settimeout(5)
            super().setup()

        def log_message(self, *args):
            pass

        def do_POST(self):
            if self.path != "/embeddings":
                self.send_error(404)
                return
            if not hmac.compare_digest(self.headers.get("Authorization", "").encode(), authorization):
                self.send_error(401)
                return
            try:
                size = int(self.headers.get("Content-Length", "0"))
                if not 0 < size <= MAX_REQUEST_BYTES:
                    self.send_error(413)
                    return
                payload = json.loads(self.rfile.read(size))
                texts = payload["texts"]
                if not isinstance(texts, list) or not 1 <= len(texts) <= MAX_BATCH_SIZE:
                    raise ValueError("Expected one to 32 texts.")
                if not all(isinstance(text, str) and 0 < len(text) <= MAX_TEXT_SCALARS for text in texts):
                    raise ValueError("Invalid text.")
            except (ValueError, KeyError, TypeError, TimeoutError):
                self.send_error(400)
                return
            body = json.dumps(encode(texts), allow_nan=False, separators=(",", ":")).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

    with LoopbackEmbeddingServer(("127.0.0.1", port), Handler) as server:
        print("Journal encoder: " + str(server.server_port), flush=True)
        server.serve_forever()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--port", type=int, default=0)
    args = parser.parse_args()
    token = os.environ.get("LIFETRACKER_EXPERIMENTAL_JOURNAL_ENCODER_TOKEN")
    if not token or not token.isascii() or not token.isprintable() or any(char.isspace() for char in token):
        parser.error("Set a nonempty ASCII encoder token without whitespace.")
    serve(args.port, token, load_encoder(args.model))


if __name__ == "__main__":
    main()
