"""Content-addressed, portable revision storage for curated presets."""

import hashlib
import json
import os
from pathlib import Path
import re
import tempfile


def encode(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"), allow_nan=False).encode()


def digest(data):
    return hashlib.sha256(data).hexdigest()


class PresetStore:
    def __init__(self, root):
        self.root = Path(root).resolve()

    def path(self, preset, relative):
        if not isinstance(preset, str) or not re.fullmatch(r"[a-f0-9]{32}", preset):
            raise ValueError("Preset ID must be 32 hexadecimal characters")
        if not isinstance(relative, str) or not re.fullmatch(r"[a-zA-Z0-9_./-]+", relative) or any(
                part in ("", ".", "..") or part.endswith(".") for part in relative.split("/")):
            raise ValueError("Invalid preset-relative file reference")
        root = self.root / preset
        if root.resolve() != root:
            raise ValueError("Preset root cannot be a symbolic link")
        path = (root / relative).resolve()
        if not path.is_relative_to(root) or path == root:
            raise ValueError("Reference escapes preset")
        return path

    def write(self, preset, relative, data, immutable=True):
        path = self.path(preset, relative)
        path.parent.mkdir(parents=True, exist_ok=True)
        descriptor, temporary = tempfile.mkstemp(dir=path.parent, suffix=".tmp")
        try:
            with os.fdopen(descriptor, "wb") as stream:
                stream.write(data)
                stream.flush()
                os.fsync(stream.fileno())
            if immutable:
                try:
                    os.link(temporary, path)
                except FileExistsError:
                    if path.read_bytes() != data:
                        raise ValueError(f"Immutable file collision: {relative}")
            else:
                os.replace(temporary, path)
        finally:
            if os.path.exists(temporary):
                os.unlink(temporary)
        return {"path": relative, "sha256": digest(data)}
