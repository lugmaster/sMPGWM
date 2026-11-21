"""Local, versioned ore and crystal material palettes."""

import json
import math
from pathlib import Path
import re
import threading
import uuid


FAMILY_NAMES = (
    'Ore1', 'Ore2', 'Ore3', 'Ore4', 'Ore5', 'Ore6', 'Ore7', 'Ore8',
    'BlackCrystal', 'BlueCrystal', 'GreenCrystal', 'OrangeCrystal',
    'PurpleCrystal', 'RedCrystal', 'WhiteCrystal', 'YellowCrystal',
)
_PRESET_ID = re.compile(r'^[a-f0-9]{32}$')
_COLOR = re.compile(r'^#[0-9a-fA-F]{6}$')
_DEFAULT_NAME = 'Original materials'
_MAX_REVISION = 2_147_483_647
MAX_MATERIALS = 64
_ENTRY_ID = re.compile(r'^(Ore|Crystal)[1-9][0-9]*$')
_COLORS = (
    '#938b74', '#b7b2a1', '#b4784d', '#b9a374', '#87977b', '#6f7861', '#826a5e', '#b6aaa0',
    '#45463e', '#4983e7', '#2be700', '#b5793e', '#cf71e7', '#e7616b', '#e7d9cc', '#e7d322',
)


def _default_preset():
    materials = {}
    for family, color in zip(FAMILY_NAMES, _COLORS):
        materials[family] = {
            'use_original': True, 'color': color, 'brightness': 1.0,
            'roughness': 0.6 if family.startswith('Ore') else 0.25,
        }
    return {'id': 'default', 'revision': 1, 'name': _DEFAULT_NAME,
            'read_only': True, 'materials': materials}


def _validate_id(value, allow_default=True):
    if type(value) is not str or not ((allow_default and value == 'default') or _PRESET_ID.fullmatch(value)):
        raise ValueError('Invalid material preset ID.')
    return value


def _validate_revision(value, minimum=1):
    if type(value) is not int or not minimum <= value <= _MAX_REVISION:
        raise ValueError(f'Preset revision must be an integer from {minimum} to {_MAX_REVISION}.')
    return value


def _validate_name(value):
    if type(value) is not str:
        raise ValueError('Preset name must be text.')
    value = value.strip()
    if not 1 <= len(value) <= 64 or any(ord(character) < 32 for character in value):
        raise ValueError('Preset name must contain 1 to 64 printable characters.')
    return value


def material_source(entry_id, settings):
    return settings.get('source_family', entry_id)


def ordered_materials(materials):
    def order(entry_id):
        source = material_source(entry_id, materials[entry_id])
        match = re.fullmatch(r'(.*?)([0-9]+)', entry_id)
        prefix, number = (match[1], int(match[2])) if match else (entry_id, 0)
        return not source.startswith('Ore'), prefix, number

    return sorted(materials, key=order)


def validate_materials(value):
    if type(value) is not dict or len(value) > MAX_MATERIALS:
        raise ValueError(f'Materials must be an object with at most {MAX_MATERIALS} entries.')
    result = {}
    for family, material in value.items():
        if (type(family) is not str or len(family) > 64
                or (family not in FAMILY_NAMES and not _ENTRY_ID.fullmatch(family))):
            raise ValueError('Invalid material entry ID.')
        if type(material) is not dict or set(material) - {'name', 'source_family', 'use_original_roughness'} != {'use_original', 'color', 'brightness', 'roughness'}:
            raise ValueError(f'{family}: expected original-material toggle, color, brightness, and roughness.')
        source = material_source(family, material)
        if type(source) is not str or source not in FAMILY_NAMES:
            raise ValueError(f'{family}: source_family must identify an existing ore or crystal family.')
        if family.startswith('Ore') != source.startswith('Ore'):
            raise ValueError(f'{family}: source_family must have the same ore or crystal type.')
        if type(material['use_original']) is not bool:
            raise ValueError(f'{family}: use_original must be true or false.')
        color = material['color']
        if type(color) is not str or not _COLOR.fullmatch(color):
            raise ValueError(f'{family}: color must use #RRGGBB format.')
        normalized = {'use_original': material['use_original'], 'color': color.lower()}
        for name, minimum, maximum in (('brightness', 0.1, 2.0), ('roughness', 0.0, 1.0)):
            number = material[name]
            if type(number) not in (int, float) or not minimum <= number <= maximum or not math.isfinite(number):
                raise ValueError(f'{family}: {name} must be a finite number from {minimum} to {maximum}.')
            normalized[name] = float(number)
        if 'name' in material:
            name = material['name']
            if type(name) is not str or not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9_-]{0,63}', name):
                raise ValueError(f'{family}: name must be 1 to 64 letters, digits, underscores or hyphens.')
            normalized['name'] = name
        if 'use_original_roughness' in material:
            if type(material['use_original_roughness']) is not bool:
                raise ValueError(f'{family}: use_original_roughness must be true or false.')
            normalized['use_original_roughness'] = material['use_original_roughness']
        if 'source_family' in material:
            normalized['source_family'] = source
        result[family] = normalized
    return {family: result[family] for family in ordered_materials(result)}


def validate_snapshot(value):
    if type(value) is not dict or set(value) != {'id', 'revision', 'name', 'read_only', 'materials'}:
        raise ValueError('Invalid material preset snapshot fields.')
    preset_id = _validate_id(value['id'])
    revision = _validate_revision(value['revision'])
    name = _validate_name(value['name'])
    if type(value['read_only']) is not bool or value['read_only'] != (preset_id == 'default'):
        raise ValueError('Only Original materials is read-only.')
    result = {'id': preset_id, 'revision': revision, 'name': name,
              'read_only': value['read_only'], 'materials': validate_materials(value['materials'])}
    if preset_id == 'default':
        if result != _default_preset():
            raise ValueError('Original materials cannot be modified.')
    elif name.casefold() == _DEFAULT_NAME.casefold():
        raise ValueError('Original materials is a reserved preset name.')
    return result


class MaterialPresetStore:
    def __init__(self, root):
        self.root = Path(root).resolve()
        self.root.mkdir(parents=True, exist_ok=True)
        self.lock = threading.RLock()

    def _directory(self, preset_id):
        _validate_id(preset_id, allow_default=False)
        path = (self.root / preset_id).resolve()
        if not path.is_relative_to(self.root):
            raise ValueError('Preset directory must remain inside the preset library.')
        return path

    def _revision_path(self, directory, revision):
        path = (directory / 'revisions' / f'{revision:06d}.json').resolve()
        if not path.is_relative_to(directory):
            raise ValueError('Preset revision must remain inside its directory.')
        return path

    def _read_pointer(self, preset_id):
        path = self._directory(preset_id) / 'preset.json'
        try:
            pointer = json.loads(path.read_text(encoding='utf-8'))
        except FileNotFoundError as error:
            raise KeyError('Material preset not found.') from error
        if type(pointer) is not dict or set(pointer) != {'id', 'current_revision'} or pointer['id'] != preset_id:
            raise ValueError('Invalid material preset pointer.')
        return _validate_revision(pointer['current_revision'])

    def get(self, preset_id, revision=0):
        _validate_id(preset_id)
        _validate_revision(revision, minimum=0)
        with self.lock:
            if preset_id == 'default':
                if revision not in (0, 1):
                    raise KeyError('Original materials revision not found.')
                return _default_preset()
            if revision == 0:
                revision = self._read_pointer(preset_id)
            path = self._revision_path(self._directory(preset_id), revision)
            try:
                snapshot = validate_snapshot(json.loads(path.read_text(encoding='utf-8')))
            except FileNotFoundError as error:
                raise KeyError('Material preset revision not found.') from error
            if snapshot['id'] != preset_id or snapshot['revision'] != revision:
                raise ValueError('Stored material preset identity does not match its path.')
            return snapshot

    def list_presets(self):
        with self.lock:
            presets = []
            for path in self.root.iterdir():
                if path.is_dir() and _PRESET_ID.fullmatch(path.name) and (path / 'preset.json').is_file():
                    presets.append(self.get(path.name))
            presets.sort(key=lambda preset: (preset['name'].casefold(), preset['id']))
            return [_default_preset(), *presets]

    def save(self, payload):
        if type(payload) is not dict or set(payload) != {'id', 'base_revision', 'name', 'materials'}:
            raise ValueError('Expected id, base_revision, name, and materials when saving a preset.')
        preset_id = payload['id']
        if preset_id is not None:
            _validate_id(preset_id, allow_default=False)
        base_revision = _validate_revision(payload['base_revision'], minimum=0)
        if preset_id is None and base_revision != 0:
            raise ValueError('A new preset must have base_revision 0.')
        name = _validate_name(payload['name'])
        if name.casefold() == _DEFAULT_NAME.casefold():
            raise ValueError('Original materials is a reserved preset name.')
        materials = validate_materials(payload['materials'])
        with self.lock:
            if preset_id is not None:
                current = self.get(preset_id)
                if current['revision'] != base_revision:
                    raise RuntimeError('This preset changed since it was loaded. Reload it before saving.')
            for existing in self.list_presets():
                if existing['id'] != preset_id and existing['name'].casefold() == name.casefold():
                    raise ValueError('A material preset with this name already exists.')
            if preset_id is None:
                preset_id = uuid.uuid4().hex
            revision = _validate_revision(base_revision + 1)
            snapshot = {'id': preset_id, 'revision': revision, 'name': name,
                        'read_only': False, 'materials': materials}
            directory = self._directory(preset_id)
            revision_path = self._revision_path(directory, revision)
            revision_path.parent.mkdir(parents=True, exist_ok=True)
            encoded = json.dumps(snapshot, indent=2) + '\n'
            try:
                with revision_path.open('x', encoding='utf-8') as file:
                    file.write(encoded)
            except FileExistsError as error:
                raise RuntimeError('This preset revision already exists; reload before saving.') from error
            pointer = directory / 'preset.json'
            temporary = directory / ('preset-' + uuid.uuid4().hex + '.tmp')
            try:
                temporary.write_text(json.dumps({'id': preset_id, 'current_revision': revision}), encoding='utf-8')
                temporary.replace(pointer)
            except OSError:
                revision_path.unlink(missing_ok=True)
                raise
            finally:
                temporary.unlink(missing_ok=True)
            return validate_snapshot(snapshot)
