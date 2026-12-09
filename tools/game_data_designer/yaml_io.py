import json

import yaml

from .unique_key_loader import UniqueKeyLoader
from .validation import schema_validator


def encode(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":"))


def parse_yaml(raw):
    value = yaml.load(raw.decode("utf-8-sig"), Loader=UniqueKeyLoader)
    if not isinstance(value, dict):
        raise ValueError("Expected a YAML object")
    encode(value)
    return value


def schema_valid(schema_json, body_json):
    try:
        value = json.loads(body_json)
        encode(value)
        return int(isinstance(value, dict) and schema_validator(schema_json).is_valid(value))
    except (ValueError, TypeError, RecursionError):
        return 0


class EntityDumper(yaml.SafeDumper):
    def represent_mapping(self, tag, mapping, flow_style=None):
        node = super().represent_mapping(tag, mapping, flow_style)
        for key, value in node.value:
            if key.value in ("Description", "Version", "SchemaVersion") and value.tag == "tag:yaml.org,2002:str":
                value.style = '"'
        return node


def render_yaml(value):
    return yaml.dump(value, Dumper=EntityDumper, allow_unicode=True, sort_keys=False, width=120).encode("utf-8")


def at_pointer(value, pointer):
    for part in pointer:
        value = value[part]
    return value


def set_pointer(value, pointer, replacement):
    at_pointer(value, pointer[:-1])[pointer[-1]] = replacement
