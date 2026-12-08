"""Schema and reference checks; runtime gameplay validation remains in the game."""

import math
from functools import lru_cache
import json

from jsonschema import Draft7Validator

from .catalog import describe_entities, describe_references, schema_for_path


def _object(properties, required=None, **extra):
    return {
        'type': 'object', 'additionalProperties': False,
        'required': list(properties) if required is None else required,
        'properties': properties, **extra,
    }


_TEXT = {'type': 'string', 'pattern': r'\S'}
_IDENTIFIER = {'type': 'string', 'pattern': r'^[a-z][a-z0-9_]*$'}
_SIZE = {'enum': ['small', 'medium', 'large']}
_SIZE_LIST = {'type': 'array', 'items': _SIZE, 'uniqueItems': True}


def _range(maximum):
    return {
        'type': 'array', 'minItems': 2, 'maxItems': 2,
        'items': {'type': 'integer', 'minimum': 0, 'maximum': maximum},
    }


_CELESTIAL_SCHEMA = _object({
    'Version': {'type': 'string', 'pattern': r'^[0-9]+\.[0-9]+$'},
    'SchemaVersion': {'type': 'string', 'const': '2.0'},
    'Celestials': {
        'type': 'array', 'minItems': 1, 'maxItems': 256,
        'items': _object({
            'Id': _IDENTIFIER, 'Name': _TEXT, 'GameType': _IDENTIFIER,
            'SupportsSpaceStation': {'type': 'boolean'}, 'SceneType': _TEXT,
            'Scene': {'type': 'string', 'pattern': r'^res://assets/world/celestial/PixelPlanets/Planets/.+\.tscn$'},
            'Dither': {'type': 'boolean'},
            'SourceResolution': {'type': 'integer', 'minimum': 16, 'maximum': 8192},
            'Layers': {'type': 'object', 'minProperties': 1, 'additionalProperties': {'type': 'boolean'}},
            'PaletteGroups': {
                'type': 'array', 'items': _object({
                    'Node': _TEXT, 'Uniform': _TEXT,
                    'Offset': {'type': 'integer', 'minimum': 0},
                    'Count': {'type': 'integer', 'minimum': 1},
                }),
            },
            'Colors': {'type': 'array', 'items': {'type': 'string', 'pattern': r'^#[0-9a-fA-F]{8}$'}},
            'Roles': {'type': 'array', 'items': {'enum': ['suns', 'planets', 'moons']}, 'uniqueItems': True},
            'Sizes': _SIZE_LIST,
            'Weight': {'type': 'number', 'exclusiveMinimum': 0, 'maximum': 1000000},
        }),
    },
})

_UNIVERSE_SCHEMA = _object({
    'Version': {'type': 'string', 'pattern': r'^[0-9]+\.[0-9]+$'},
    'SchemaVersion': {'type': 'string', 'const': '2.0'},
    'Seed': {'type': 'integer', 'exclusiveMinimum': -9007199254740992, 'exclusiveMaximum': 9007199254740992},
    'Layout': {'enum': ['disk', 'gaussian', 'spiral', 'ring']},
    'Margin': {'type': 'number', 'minimum': 0, 'maximum': 100000},
    'Planets': _range(30),
    'RequiredPlanets': _object({size: _IDENTIFIER for size in ('small', 'medium', 'large')}, required=[]),
    'Sizes': _object({
        size: _object({
            'Name': _TEXT,
            'Systems': _object({size: _range(100) for size in ('small', 'medium', 'large')}),
            'AllowedPlanetSizes': {**_SIZE_LIST, 'minItems': 1},
            'Moons': _object({size: _range(10) for size in ('small', 'medium', 'large')}),
        }) for size in ('small', 'medium', 'large')
    }),
})


def basic_schema_for_path(path: str) -> dict | None:
    if path == 'worlds/celestial_definitions.yml':
        return _CELESTIAL_SCHEMA
    if path == 'worlds/universe.yml':
        return _UNIVERSE_SCHEMA
    return None


@lru_cache(maxsize=64)
def _validator(schema_json: str):
    schema = json.loads(schema_json)
    Draft7Validator.check_schema(schema)
    return Draft7Validator(schema)


def schema_errors(document, schema: dict, path: str) -> list[str]:
    validator = _validator(json.dumps(schema, sort_keys=True))
    errors = []
    for error in validator.iter_errors(document):
        location = '/'.join(str(part) for part in error.absolute_path)
        errors.append(f'{path}:{location}: {error.message}')
        if len(errors) >= 100:
            break
    return errors


def validate_documents(documents: dict, schemas: dict) -> list[str]:
    errors = []

    def finite_values(value, path):
        if isinstance(value, float) and not math.isfinite(value):
            errors.append(f'{path}: numbers must be finite')
        elif isinstance(value, dict):
            for key, entry in value.items():
                finite_values(entry, f'{path}/{key}')
        elif isinstance(value, list):
            for index, entry in enumerate(value):
                finite_values(entry, f'{path}/{index}')

    for path, document in documents.items():
        finite_values(document, path)
        schema_path = schema_for_path(path)
        schema = schemas.get(schema_path) if schema_path else basic_schema_for_path(path)
        if schema is None:
            errors.append(f'{path}: missing schema {schema_path}')
        else:
            errors.extend(schema_errors(document, schema, path))
        if len(errors) >= 100:
            return errors[:100]
    if errors:
        return errors

    entities = {}
    for entity in describe_entities(documents):
        key = (entity.kind, entity.key)
        if key in entities:
            errors.append(f'{entity.document}: duplicate {entity.kind} identifier {entity.key!r}')
        entities[key] = entity
    for reference in describe_references(documents):
        if (reference.target_kind, reference.target_key) not in entities:
            location = '/'.join(str(part) for part in reference.pointer)
            errors.append(f'{reference.document}:{location}: unknown {reference.target_kind} reference {reference.target_key!r}')
        if len(errors) >= 100:
            break
    return errors
