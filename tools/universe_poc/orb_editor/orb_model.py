"""Orb recipe validation and collection-owned size eligibility."""

import math
import re

from .collection_catalogue import BODY_ROLES, SCENES, SIZES
from .preset_store import digest, encode

SEED_POLICY = "shared-preset-sha256-v1"
SELECTION_POLICY = "scoped-exhaustion-sha256-v1"
TUPLE_SELECTION_POLICY = "global-tuple-exhaustion-sha256-v1"


def color_identity(color):
    return digest(encode([color['scene_type'], color['slots'], color['rgba']]))


def validate_color(color, catalogue):
    if not isinstance(color, dict) or color.get('format_version') != 1:
        raise ValueError('Unsupported color format')
    scene = catalogue[color['scene_type']]
    if not isinstance(color.get('name'), str) or not color['name'].strip() or len(color['name']) > 120:
        raise ValueError('Color preset requires a name of 1..120 characters')
    if color['slots'] != scene['slots'] or len(color['rgba']) != len(scene['slots']):
        raise ValueError('Incompatible palette slots')
    if color.get('palette_groups') != scene['palette_groups']:
        raise ValueError('Incompatible palette groups')
    for value in color['rgba']:
        if not isinstance(value, str) or not re.fullmatch(r'#[0-9a-f]{8}', value):
            raise ValueError('Colors must be canonical lowercase RGBA hex values')
    if color['color_preset_id'] != color_identity(color):
        raise ValueError('Color content identity mismatch')


def validate_orb(orb, colors, catalogue, allow_empty=False):
    if not isinstance(orb, dict) or orb.get('model_version') != 3:
        raise ValueError('Unsupported orb model version')
    if 'size_types' in orb:
        raise ValueError('Size types belong to collection membership, not orb presets')
    if not re.fullmatch(r'[a-f0-9]{32}', orb['orb_preset_id']):
        raise ValueError('Invalid semantic orb ID')
    if not isinstance(orb.get('name'), str) or not orb['name'].strip() or len(orb['name']) > 120:
        raise ValueError('Orb preset requires a name of 1..120 characters')
    scene = catalogue[orb['scene_type']]
    roles = orb['body_roles']
    if (not isinstance(roles, list) or not roles or any(role not in BODY_ROLES for role in roles)
            or len(roles) != len(set(roles))):
        raise ValueError('Invalid eligibility: body_roles')
    recipe = orb['construction']
    if recipe['scene'] != 'res://Planets/' + SCENES[orb['scene_type']] + '.tscn' or recipe['source_resolution'] != 4096:
        raise ValueError('Invalid scene or source resolution')
    if set(recipe['layers']) != {layer['id'] for layer in scene['layers']} or any(type(v) is not bool for v in recipe['layers'].values()):
        raise ValueError('Invalid layer recipe')
    if recipe.get('palette_groups') != scene['palette_groups']:
        raise ValueError('Incompatible construction palette groups')
    if type(recipe.get('dither')) is not bool:
        raise ValueError('Dither must be boolean')
    rotation, light = recipe.get('rotation_radians'), recipe.get('light_origin')
    if type(rotation) not in (int, float) or not math.isfinite(rotation):
        raise ValueError('Base orientation must be finite')
    if not isinstance(light, list) or len(light) != 2 or any(type(v) not in (int, float) or not math.isfinite(v) for v in light):
        raise ValueError('Light origin requires two finite coordinates')
    provenance = orb.get('provenance', {})
    if not isinstance(provenance, dict):
        raise ValueError('Invalid renderer provenance')
    for field in ('upstream_fingerprint', 'adapter_fingerprint', 'renderer_fingerprint'):
        if not isinstance(provenance.get(field), str) or not re.fullmatch(r'[a-f0-9]{64}', provenance[field]):
            raise ValueError('Missing renderer provenance: ' + field)
    if not isinstance(provenance.get('engine_version'), str) or not provenance['engine_version']:
        raise ValueError('Missing engine identity')
    if orb['seed_policy'] != SEED_POLICY or not isinstance(orb['seed_salt'], str):
        raise ValueError('Unsupported surface seed policy')
    if not isinstance(orb['tuples'], list) or (not orb['tuples'] and not allow_empty):
        raise ValueError('Orb preset requires at least one tuple')
    seen = set()
    for item in orb['tuples']:
        if set(item) != {'frame_index', 'color_preset_id'}:
            raise ValueError('Tuples contain only frame and color references')
        frame, identity = item['frame_index'], item['color_preset_id']
        if type(frame) is not int or not 0 <= frame < 9:
            raise ValueError('Frame index must be 0..8')
        color = colors[identity]
        validate_color(color, catalogue)
        if color['scene_type'] != orb['scene_type']:
            raise ValueError('Tuple palette is incompatible with scene')
        key = (frame, color_identity(color))
        if key in seen:
            raise ValueError('Duplicate frame/color tuple')
        seen.add(key)


def orb_revision(orb):
    content = {key: value for key, value in orb.items() if key != 'revision'}
    content['body_roles'] = sorted(content['body_roles'])
    content['tuples'] = sorted(content['tuples'], key=lambda item: (item['frame_index'], item['color_preset_id']))
    return digest(encode(content))


def validate_collection(collection, catalogue, allow_incomplete=True):
    if not isinstance(collection, dict):
        raise ValueError('Collection content must be an object')
    version = collection.get('model_version')
    fields = {'model_version', 'seed_policy', 'orb_presets', 'colors'}
    if version == 4:
        fields.update(('member_pins', 'member_sizes'))
    if set(collection) != fields or version not in (2, 4):
        raise ValueError('Unsupported collection schema')
    if collection['seed_policy'] != SEED_POLICY:
        raise ValueError('Unsupported surface policy')
    if not isinstance(collection['colors'], dict) or not isinstance(collection['orb_presets'], list):
        raise ValueError('Invalid collection members')
    for identity, color in collection['colors'].items():
        validate_color(color, catalogue)
        if identity != color['color_preset_id']:
            raise ValueError('Color map identity mismatch')
    seen = set()
    for orb in collection['orb_presets']:
        validate_orb(orb, collection['colors'], catalogue, allow_empty=allow_incomplete and version == 2)
        identity = orb['orb_preset_id']
        if identity in seen:
            raise ValueError('Duplicate semantic orb ID')
        seen.add(identity)
        if orb.get('revision') != orb_revision(orb):
            raise ValueError('Orb revision mismatch')
    if version == 4:
        validate_member_sizes(collection['member_sizes'], seen)
        pins = collection['member_pins']
        if not isinstance(pins, list) or len(pins) != len(seen):
            raise ValueError('Every collection member requires one immutable revision pin')
        snapshots = {orb['orb_preset_id']: orb for orb in collection['orb_presets']}
        pinned = set()
        for pin in pins:
            if set(pin) != {'orb_preset_id', 'revision', 'manifest'}:
                raise ValueError('Invalid member pin schema')
            identity, manifest = pin['orb_preset_id'], pin['manifest']
            if identity in pinned or identity not in snapshots:
                raise ValueError('Duplicate or unknown member pin')
            pinned.add(identity)
            if (not isinstance(manifest, dict) or set(manifest) != {'format_version', 'kind', 'name', 'content'}
                    or manifest['format_version'] != 2 or manifest['kind'] != 'orb_preset'
                    or digest(encode(manifest)) != pin['revision']):
                raise ValueError('Invalid owned orb revision envelope')
            content = manifest['content']
            if content.get('model_version') != 2 or len(content.get('orb_presets', [])) != 1:
                raise ValueError('Invalid owned orb snapshot')
            validate_collection(content, catalogue)
            snapshot = content['orb_presets'][0]
            validate_orb(snapshot, content['colors'], catalogue)
            if snapshot != snapshots[identity] or manifest['name'] != snapshot['name']:
                raise ValueError('Member snapshot does not match its pinned revision')
            for item in snapshot['tuples']:
                color_id = item['color_preset_id']
                if ({key: value for key, value in content['colors'][color_id].items() if key != 'name'}
                        != {key: value for key, value in collection['colors'][color_id].items() if key != 'name'}):
                    raise ValueError('Member color does not match its pinned revision')
    if not allow_incomplete and not coverage(collection, catalogue)['ready']:
        raise ValueError('Collection must cover all twelve role/size combinations')


def coverage(collection, catalogue):
    errors, valid, seen = [], [], set()
    for orb in collection['orb_presets']:
        try:
            if orb['orb_preset_id'] in seen:
                raise ValueError('Duplicate semantic orb ID')
            seen.add(orb['orb_preset_id'])
            validate_orb(orb, collection['colors'], catalogue)
            valid.append(orb)
        except (ValueError, KeyError, TypeError) as error:
            errors.append(str(error))
    member_sizes = collection.get('member_sizes', {})
    try:
        validate_member_sizes(member_sizes, seen)
    except ValueError as error:
        errors.append(str(error))
        member_sizes = {}
    matrix = {role: {size: bool(eligible(valid, member_sizes, role, size)) for size in SIZES} for role in BODY_ROLES}
    missing = [f'{role}/{size}' for role in BODY_ROLES for size in SIZES if not matrix[role][size]]
    return {'ready': not errors and not missing, 'errors': errors, 'missing': missing, 'coverage': matrix}


def validate_member_sizes(member_sizes, identities):
    if not isinstance(member_sizes, dict) or set(member_sizes) != set(identities):
        raise ValueError('Every collection member requires its own size selection')
    for sizes in member_sizes.values():
        if (not isinstance(sizes, list) or any(size not in SIZES for size in sizes)
                or len(sizes) != len(set(sizes))):
            raise ValueError('Invalid collection member size types')


def eligible(orbs, member_sizes, role, size):
    return sorted((orb for orb in orbs if role in orb['body_roles']
                   and size in member_sizes.get(orb['orb_preset_id'], [])), key=lambda orb: orb['orb_preset_id'])


def surface_seed(world_seed, orb):
    return int(digest(encode([SEED_POLICY, world_seed, orb['orb_preset_id'], orb['seed_salt']])), 16) % (2**31 - 1) + 1
