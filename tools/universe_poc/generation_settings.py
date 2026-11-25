"""Named generation inputs stored alongside the local workshop."""

import hashlib
import json
import os
import re
import tempfile

from generate import encode, validate

MAX_BYTES = 16384


def validate_preset(preset):
    if not isinstance(preset, dict) or set(preset) != {'name', 'collection', 'collection_revision', 'seed', 'settings'}:
        raise ValueError('Expected name, collection, collection_revision, seed, and settings')
    name = preset['name']
    if not isinstance(name, str) or not 1 <= len(name.strip()) <= 120:
        raise ValueError('Settings preset requires a name of 1..120 characters')
    for field, length in (('collection', 32), ('collection_revision', 64)):
        if not isinstance(preset[field], str) or not re.fullmatch('[a-f0-9]{' + str(length) + '}', preset[field]):
            raise ValueError('Invalid ' + field)
    seed = preset['seed']
    if type(seed) is not int or not -(2**53) < seed < 2**53:
        raise ValueError('Seed must be a safe integer')
    if not isinstance(preset['settings'], dict):
        raise ValueError('Settings must be an object')
    validate(preset['settings'])
    return {**preset, 'name': name.strip()}


def filename(name):
    return hashlib.sha256(name.encode('utf-8')).hexdigest() + '.json'


def save(root, preset):
    preset = validate_preset(preset)
    content = encode(preset)
    if len(content) > MAX_BYTES:
        raise ValueError('Settings presets must contain at most 16 KiB of JSON')
    directory = root / 'generation_settings'
    directory.mkdir(parents=True, exist_ok=True)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(dir=directory, suffix='.tmp', delete=False) as stream:
            temporary = stream.name
            stream.write(content)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, directory / filename(preset['name']))
    finally:
        if temporary is not None and os.path.exists(temporary):
            os.unlink(temporary)
    return preset


def list_presets(root):
    presets = []
    for path in sorted((root / 'generation_settings').glob('*.json')):
        try:
            with path.open('rb') as stream:
                content = stream.read(MAX_BYTES + 1)
            if len(content) > MAX_BYTES:
                raise ValueError('File exceeds 16 KiB')
            preset = validate_preset(json.loads(content))
            if path.name != filename(preset['name']):
                raise ValueError('Filename does not match the preset name')
            presets.append(preset)
        except (ValueError, KeyError, TypeError, OverflowError, OSError) as error:
            raise ValueError(f'Cannot load generation settings file {path.name}: {error}') from error
    presets.sort(key=lambda preset: (preset['name'].casefold(), preset['name']))
    return presets
