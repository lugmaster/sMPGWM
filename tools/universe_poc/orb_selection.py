"""Exhaust eligible recipes and frame/palette variants before repeating them."""

import hashlib
import json

SEED_POLICY = 'shared-preset-sha256-v1'
SELECTION_POLICY = 'scoped-exhaustion-sha256-v1'
TUPLE_SELECTION_POLICY = 'global-tuple-exhaustion-sha256-v1'


def _digest(value):
    encoded = json.dumps(value, sort_keys=True, separators=(',', ':'), allow_nan=False).encode()
    return int(hashlib.sha256(encoded).hexdigest(), 16)


def _choice(count, *key):
    limit = 2**256 - 2**256 % count
    counter = 0
    while True:
        value = _digest(['choice-sha256-v1', *key, counter])
        if value < limit:
            return value % count
        counter += 1


def surface_seed(world_seed, orb):
    return _digest([SEED_POLICY, world_seed, orb['orb_preset_id'], orb['seed_salt']]) % (2**31 - 1) + 1


def select(orbs, member_sizes, role, size, world_seed, body_id, usage, tuple_usage):
    eligible = sorted((orb for orb in orbs if role in orb['body_roles'] and
                       size in member_sizes[orb['orb_preset_id']] and orb['tuples']), key=lambda orb: orb['orb_preset_id'])
    if not eligible:
        raise ValueError(f'Collection has no eligible {role} recipe for {size}')
    least_used = min(usage.get(orb['orb_preset_id'], 0) for orb in eligible)
    pool = [orb for orb in eligible if usage.get(orb['orb_preset_id'], 0) == least_used]
    orb = pool[_choice(len(pool), SELECTION_POLICY, 'preset', world_seed, 0, body_id)]
    identity = orb['orb_preset_id']
    tuples = sorted(orb['tuples'], key=lambda item: (item['frame_index'], item['color_preset_id']))
    counts = [tuple_usage.get((identity, item['frame_index'], item['color_preset_id']), 0) for item in tuples]
    least_used = min(counts)
    pool = [item for item, count in zip(tuples, counts) if count == least_used]
    item = pool[_choice(len(pool), TUPLE_SELECTION_POLICY, 'tuple', world_seed, 0, body_id, identity)]
    usage[identity] = usage.get(identity, 0) + 1
    key = (identity, item['frame_index'], item['color_preset_id'])
    tuple_usage[key] = tuple_usage.get(key, 0) + 1
    return orb, item, surface_seed(world_seed, orb)
