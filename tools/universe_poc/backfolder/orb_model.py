"""Version-two recipe validation and portable deterministic selection."""

import math
import re

from collection_catalogue import BODY_ROLES, SCENES, SIZES
from preset_store import digest, encode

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
    if not isinstance(orb, dict) or orb.get('model_version') != 2:
        raise ValueError('Unsupported orb model version')
    if not re.fullmatch(r'[a-f0-9]{32}', orb['orb_preset_id']):
        raise ValueError('Invalid semantic orb ID')
    if not isinstance(orb.get('name'), str) or not orb['name'].strip() or len(orb['name']) > 120:
        raise ValueError('Orb preset requires a name of 1..120 characters')
    scene = catalogue[orb['scene_type']]
    for field, allowed in (('body_roles', BODY_ROLES), ('size_types', SIZES)):
        values = orb[field]
        if not isinstance(values, list) or not values or len(values) != len(set(values)) or any(v not in allowed for v in values):
            raise ValueError('Invalid eligibility: ' + field)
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
    content['size_types'] = sorted(content['size_types'])
    content['tuples'] = sorted(content['tuples'], key=lambda item: (item['frame_index'], item['color_preset_id']))
    return digest(encode(content))


def validate_collection(collection, catalogue, allow_incomplete=True):
    if not isinstance(collection, dict):
        raise ValueError('Collection content must be an object')
    version = collection.get('model_version')
    fields = {'model_version', 'seed_policy', 'orb_presets', 'colors'}
    if version == 3:
        fields.add('member_pins')
    if set(collection) != fields or version not in (2, 3):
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
    if version == 3:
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
    matrix = {role: {size: bool(eligible(valid, role, size)) for size in SIZES} for role in BODY_ROLES}
    missing = [f'{role}/{size}' for role in BODY_ROLES for size in SIZES if not matrix[role][size]]
    return {'ready': not errors and not missing, 'errors': errors, 'missing': missing, 'coverage': matrix}


def eligible(orbs, role, size):
    return sorted((orb for orb in orbs if role in orb['body_roles'] and size in orb['size_types']), key=lambda orb: orb['orb_preset_id'])


def bounded_choice(count, *key):
    if count <= 0:
        raise ValueError('Cannot choose from an empty pool')
    limit = 2**256 - 2**256 % count
    counter = 0
    while True:
        value = int(digest(encode(['choice-sha256-v1', *key, counter])), 16)
        if value < limit:
            return value % count
        counter += 1


def surface_seed(world_seed, orb):
    return int(digest(encode([SEED_POLICY, world_seed, orb['orb_preset_id'], orb['seed_salt']])), 16) % (2**31 - 1) + 1


def select(orbs, role, size, world_seed, layout_index, body_id, usage=None, tuple_usage=None):
    pool = eligible(orbs, role, size)
    if usage is None:
        choice_key = ('preset', world_seed, layout_index, body_id)
    else:
        if not pool:
            raise ValueError('Cannot choose from an empty pool')
        least_used = min(usage.get(orb['orb_preset_id'], 0) for orb in pool)
        pool = [orb for orb in pool if usage.get(orb['orb_preset_id'], 0) == least_used]
        choice_key = (SELECTION_POLICY, 'preset', world_seed, layout_index, body_id)
    orb = pool[bounded_choice(len(pool), *choice_key)]
    identity = orb['orb_preset_id']
    tuples = sorted(orb['tuples'], key=lambda item: (item['frame_index'], item['color_preset_id']))
    if tuple_usage is None:
        tuple_key = ('tuple', world_seed, layout_index, body_id, identity)
    else:
        counts = [tuple_usage.get((identity, item['frame_index'], item['color_preset_id']), 0) for item in tuples]
        least_used = min(counts)
        tuples = [item for item, count in zip(tuples, counts) if count == least_used]
        tuple_key = (TUPLE_SELECTION_POLICY, 'tuple', world_seed, layout_index, body_id, identity)
    item = tuples[bounded_choice(len(tuples), *tuple_key)]
    if usage is not None:
        usage[identity] = usage.get(identity, 0) + 1
    if tuple_usage is not None:
        tuple_identity = (identity, item['frame_index'], item['color_preset_id'])
        tuple_usage[tuple_identity] = tuple_usage.get(tuple_identity, 0) + 1
    return orb, item, surface_seed(world_seed, orb)


def select_system(orbs, system, world_seed, layout_index, tuple_usage=None):
    system_usage = {}
    sun = system['sun']
    yield (sun, *select(orbs, 'suns', sun['size_set'], world_seed, layout_index, sun['id'], system_usage, tuple_usage))
    for planet in sorted(system['planets'], key=lambda body: body['id']):
        yield (planet, *select(orbs, 'planets', planet['size_set'], world_seed, layout_index, planet['id'], system_usage, tuple_usage))
        moon_usage = {}
        for moon in sorted(planet['moons'], key=lambda body: body['id']):
            yield (moon, *select(orbs, 'moons', moon['size_set'], world_seed, layout_index, moon['id'], moon_usage, tuple_usage))
