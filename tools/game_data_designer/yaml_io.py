import json
from functools import lru_cache

import yaml
from jsonschema import Draft7Validator

from .unique_key_loader import UniqueKeyLoader


def encode(value):
    return json.dumps(value, ensure_ascii=False, allow_nan=False, separators=(",", ":"))


def parse_yaml(raw):
    value = yaml.load(raw.decode("utf-8-sig"), Loader=UniqueKeyLoader)
    if not isinstance(value, dict):
        raise ValueError("Expected a YAML object")
    encode(value)
    return value


@lru_cache(maxsize=128)
def validator(schema_json):
    schema = json.loads(schema_json)
    Draft7Validator.check_schema(schema)
    return Draft7Validator(schema)


def schema_valid(schema_json, body_json):
    try:
        value = json.loads(body_json)
        encode(value)
        return int(isinstance(value, dict) and validator(schema_json).is_valid(value))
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
