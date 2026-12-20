"""Named celestial catalogues and the single game-format export."""

from copy import deepcopy
import math
import os
from pathlib import Path
import re
import tempfile
import threading

import yaml


ROLES = ("suns", "planets", "moons")
SIZES = ("large", "medium", "small")
SCENE_PREFIX = "res://assets/world/celestial/PixelPlanets/Planets/"
CELESTIAL_FIELDS = {"id", "name", "game_type", "supports_space_station", "scene_type", "scene", "dither", "source_resolution",
                    "layers", "palette_groups", "colors", "roles", "sizes", "weight"}

YAML_FIELDS = {key: "".join(part.capitalize() for part in key.split("_"))
               for key in CELESTIAL_FIELDS | {"version", "schema_version", "celestials", "node", "uniform", "offset", "count"}}


def yaml_fields(value, reading=False):
    fields = {v: k for k, v in YAML_FIELDS.items()} if reading else YAML_FIELDS
    if isinstance(value, list):
        return [yaml_fields(item, reading) for item in value]
    if not isinstance(value, dict):
        return value
    result = {}
    for key, item in value.items():
        if key not in fields:
            raise ValueError("Unexpected YAML field: " + key)
        result[fields[key]] = item if key in ("Layers", "layers") else yaml_fields(item, reading)
    return result

MAX_BYTES = 2 * 1024 * 1024


class UniqueKeyLoader(yaml.SafeLoader):
    pass


def unique_mapping(loader, node, deep=False):
    result = {}
    for key_node, value_node in node.value:
        key = loader.construct_object(key_node, deep=deep)
        if not isinstance(key, str):
            raise ValueError("YAML field names must be strings")
        if key in result:
            raise ValueError("Duplicate YAML field: " + key)
        result[key] = loader.construct_object(value_node, deep=deep)
    return result


UniqueKeyLoader.add_constructor(yaml.resolver.BaseResolver.DEFAULT_MAPPING_TAG, unique_mapping)


def require_fields(value, fields, label):
    if not isinstance(value, dict) or set(value) != set(fields):
        raise ValueError(label + " has unexpected or missing fields")


def require_text(value, label):
    if not isinstance(value, str) or not value.strip():
        raise ValueError(label + " must be a nonempty string")
    return value


def require_number(value, label, maximum=None):
    if type(value) not in (int, float):
        raise ValueError(label + " must be a positive finite number")
    try:
        valid = math.isfinite(value) and value > 0 and (maximum is None or value <= maximum)
    except OverflowError:
        valid = False
    if not valid:
        raise ValueError(label + " must be a positive finite number" +
                         (" no greater than " + str(maximum) if maximum is not None else ""))


def require_strings(value, label, allowed=None, allow_empty=False):
    if not isinstance(value, list) or (not value and not allow_empty):
        raise ValueError(label + " must be a " + ("nonempty " if not allow_empty else "") + "list")
    for item in value:
        require_text(item, label)
        if allowed is not None and item not in allowed:
            raise ValueError("Unknown " + label + ": " + item)


def validate_celestial(value):
    require_fields(value, CELESTIAL_FIELDS, "Celestial")
    identity = require_text(value["id"], "Celestial ID")
    if not re.fullmatch(r"[a-z0-9_]+", identity):
        raise ValueError("Celestial IDs must contain lowercase letters, digits, or underscores")
    if not re.fullmatch(r"[a-z0-9_]+", require_text(value["game_type"], "Game type")):
        raise ValueError("Game types must contain lowercase letters, digits, or underscores")
    if type(value["supports_space_station"]) is not bool:
        raise ValueError("SupportsSpaceStation must be a boolean")
    require_text(value["name"], "Celestial name")
    require_text(value["scene_type"], "Scene type")
    scene = require_text(value["scene"], "Scene")
    if not scene.startswith(SCENE_PREFIX) or not scene.endswith(".tscn") or ".." in scene:
        raise ValueError("Scene must reference a bundled celestial scene")
    if type(value["dither"]) is not bool:
        raise ValueError("Dither must be a boolean")
    resolution = value["source_resolution"]
    if type(resolution) is not int or not 16 <= resolution <= 8192:
        raise ValueError("Source resolution must be an integer in 16..8192")
    layers = value["layers"]
    if not isinstance(layers, dict) or not layers:
        raise ValueError("Celestial layers are required")
    for name, enabled in layers.items():
        require_text(name, "Layer name")
        if type(enabled) is not bool:
            raise ValueError("Layer visibility must be a boolean")
    colors = value["colors"]
    require_strings(colors, "Colors")
    for color in colors:
        if not re.fullmatch(r"#[a-fA-F0-9]{8}", color):
            raise ValueError("Colors must use #RRGGBBAA format")
    groups = value["palette_groups"]
    if not isinstance(groups, list):
        raise ValueError("Palette groups must be a list")
    for group in groups:
        require_fields(group, ("node", "uniform", "offset", "count"), "Palette group")
        require_text(group["node"], "Palette node")
        require_text(group["uniform"], "Palette uniform")
        offset, count = group["offset"], group["count"]
        if type(offset) is not int or type(count) is not int or offset < 0 or count < 1 or offset + count > len(colors):
            raise ValueError("Palette group exceeds color bounds")
    if value["scene_type"] == "star" and (layers != {"Star": True} or len(colors) != 4 or
            groups != [{"node": "Star", "uniform": "colors", "offset": 0, "count": 4}]):
        raise ValueError("Stars require one visible surface and four surface colors")
    require_strings(value["roles"], "Roles", ROLES)
    require_strings(value["sizes"], "Sizes", SIZES, allow_empty=True)
    if len(set(value["sizes"])) != len(value["sizes"]):
        raise ValueError("Celestial sizes must be unique")
    require_number(value["weight"], "Weight", 1000000)
    return value


def validate_definition(value):
    require_fields(value, ("name", "version", "celestials"), "Definition")
    name = require_text(value["name"], "Definition name")
    if len(name) > 120 or name != name.strip():
        raise ValueError("Definition names must contain at most 120 characters without surrounding spaces")
    definition_key(name)
    if not isinstance(value["version"], str) or not re.fullmatch(r"5\.[0-9]+", value["version"]):
        raise ValueError("Version must be 5 followed by a period and a numeric revision, such as 5.0")
    entries = value["celestials"]
    if not isinstance(entries, list) or not 1 <= len(entries) <= 256:
        raise ValueError("A definition requires 1..256 celestials")
    ids = set()
    for celestial in entries:
        validate_celestial(celestial)
        if celestial["id"] in ids:
            raise ValueError("Duplicate celestial ID: " + celestial["id"])
        ids.add(celestial["id"])
    return value


def definition_key(name):
    require_text(name, "Definition name")
    separated = re.sub(r"([a-z0-9])([A-Z])", r"\1_\2", name)
    key = re.sub(r"[^a-z0-9]+", "_", separated.lower()).strip("_")
    if not key or key in {"con", "prn", "aux", "nul"} or re.fullmatch(r"(?:com|lpt)[1-9]", key):
        raise ValueError("Definition name must produce a usable filename")
    return key


class DefinitionStore:
    def __init__(self, root):
        self.root = Path(root).resolve()
        self.lock = threading.RLock()

    def _checked(self, path):
        if path.resolve() != path or not path.is_relative_to(self.root):
            raise ValueError("Definition and export paths must remain inside the tool without symbolic links")
        return path

    def _path(self, key):
        if not isinstance(key, str) or not re.fullmatch(r"[a-z0-9]+(?:_[a-z0-9]+)*", key):
            raise ValueError("Invalid definition key")
        return self._checked(self.root / "definitions" / (key + ".yml"))

    def _read(self, key):
        path = self._path(key)
        if path.stat().st_size > MAX_BYTES:
            raise ValueError("Definition exceeds the 2 MiB limit")
        try:
            document = yaml_fields(yaml.load(path.read_text(encoding="utf-8"), Loader=UniqueKeyLoader), reading=True)
        except yaml.YAMLError as error:
            raise ValueError("Invalid definition YAML: " + str(error)) from error
        validate_definition(document)
        if definition_key(document["name"]) != key:
            raise ValueError("Definition filename does not match its name")
        return {"key": key, **document}

    def load(self, key):
        with self.lock:
            return self._read(key)

    def list(self):
        with self.lock:
            directory = self._checked(self.root / "definitions")
            entries = []
            for path in sorted(directory.glob("*.yml")):
                document = self._read(path.stem)
                entries.append({field: document[field] for field in ("key", "name", "version")})
            return entries

    def _write(self, path, document):
        content = yaml.safe_dump(yaml_fields(document), sort_keys=False, allow_unicode=True).encode("utf-8")
        if len(content) > MAX_BYTES:
            raise ValueError("Definition exceeds the 2 MiB limit")
        self._checked(path)
        path.parent.mkdir(parents=True, exist_ok=True)
        temporary = None
        try:
            with tempfile.NamedTemporaryFile(dir=path.parent, prefix=".catalogue-", suffix=".tmp", delete=False) as stream:
                temporary = Path(stream.name)
                stream.write(content)
                stream.flush()
                os.fsync(stream.fileno())
            self._checked(path)
            os.replace(temporary, path)
        finally:
            if temporary is not None:
                temporary.unlink(missing_ok=True)

    def save(self, payload):
        require_fields(payload, ("key", "name", "version", "celestials", "save_as"), "Save request")
        if type(payload["save_as"]) is not bool:
            raise ValueError("save_as must be a boolean")
        document = deepcopy({field: payload[field] for field in ("name", "version", "celestials")})
        validate_definition(document)
        key = definition_key(document["name"])
        with self.lock:
            old_key = payload["key"]
            if old_key is not None:
                self._read(old_key)
            path = self._path(key)
            if path.exists() and (payload["save_as"] or old_key != key):
                raise ValueError("A definition with that filename already exists")
            self._write(path, document)
            if old_key is not None and old_key != key and not payload["save_as"]:
                self._path(old_key).unlink()
            return {"key": key, **document}

    def delete(self, key):
        with self.lock:
            self._path(key).unlink()
            return {"deleted": key}

    def export(self, key):
        with self.lock:
            document = self._read(key)
            exported = {"version": document["version"], "schema_version": "5.0", "celestials": document["celestials"]}
            self._write(self.root / "export" / "celestial_definitions.yml", exported)
            return {"path": "export/celestial_definitions.yml", "version": document["version"],
                    "count": len(document["celestials"])}
