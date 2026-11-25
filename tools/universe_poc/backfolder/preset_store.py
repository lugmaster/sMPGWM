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

    def verify(self, preset, files):
        seen = set()
        for item in files:
            if item["path"] in seen or not re.fullmatch(r"[a-f0-9]{64}", item["sha256"]):
                raise ValueError("Invalid or duplicate file reference")
            seen.add(item["path"])
            path = self.path(preset, item["path"])
            if not path.is_file() or digest(path.read_bytes()) != item["sha256"]:
                raise ValueError(f"Missing or altered asset: {item['path']}")

    def save(self, preset, name, settings, entries, files):
        self.verify(preset, files)
        unique = {}
        for entry in entries:
            key = entry["asset_id"]
            if key in unique and unique[key] != entry:
                raise ValueError("Conflicting asset identity")
            unique[key] = entry
        manifest = {"format_version": 1, "settings": settings,
                    "entries": [unique[key] for key in sorted(unique)],
                    "files": sorted(files, key=lambda item: item["path"])}
        data = encode(manifest)
        revision = digest(data)
        self.write(preset, f"revisions/{revision}.json", data)
        self.write(preset, "preset.json", encode({"format_version": 1, "id": preset,
                   "name": name, "current_revision": revision}), immutable=False)
        return revision

    def load(self, preset, revision=None):
        if revision is None:
            header = json.loads(self.path(preset, "preset.json").read_bytes())
            if header.get("format_version") != 1:
                raise ValueError("Incompatible preset format")
            revision = header["current_revision"]
        if not isinstance(revision, str) or not re.fullmatch(r"[a-f0-9]{64}", revision):
            raise ValueError("Invalid revision ID")
        data = self.path(preset, f"revisions/{revision}.json").read_bytes()
        if digest(data) != revision:
            raise ValueError("Altered revision manifest")
        manifest = json.loads(data)
        if manifest.get("format_version") != 1:
            raise ValueError("Incompatible revision format")
        self.verify(preset, manifest["files"])
        return manifest

    def copy_revision(self, preset, revision, destination, name):
        manifest = self.load(preset, revision)
        for item in manifest["files"]:
            self.write(destination, item["path"], self.path(preset, item["path"]).read_bytes())
        return self.save(destination, name, manifest["settings"], manifest["entries"], manifest["files"])
