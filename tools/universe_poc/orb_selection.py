"""Exhaust eligible recipes and their nine static appearance variants."""

import hashlib
import json

SEED_POLICY = 'world-preset-sha256-v3'
SELECTION_POLICY = 'scoped-exhaustion-sha256-v1'
VARIANT_COUNT = 9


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
    return _digest([SEED_POLICY, world_seed, orb['orb_preset_id']]) % (2**31 - 1) + 1


def select_frame(preset_id, world_seed, body_id, usage):
    counts = usage.get(preset_id)
    if counts is None:
        counts = [0] * VARIANT_COUNT
        usage[preset_id] = counts
    least_used = min(counts)
    choices = [index for index, count in enumerate(counts) if count == least_used]
    frame = choices[_choice(len(choices), 'static-variant-v1', world_seed, preset_id, body_id)]
    counts[frame] += 1
    return frame


def select(orbs, member_sizes, role, size, world_seed, body_id, usage, avoid_preset=None):
    eligible = sorted((orb for orb in orbs if role in orb['body_roles'] and
                       size in member_sizes[orb['orb_preset_id']] and orb.get('color_preset_id')), key=lambda orb: orb['orb_preset_id'])
    if not eligible:
        raise ValueError(f'Collection has no eligible {role} recipe for {size}')
    if avoid_preset is not None:
        alternatives = [orb for orb in eligible if orb['orb_preset_id'] != avoid_preset]
        if alternatives:
            eligible = alternatives
    least_used = min(usage.get(orb['orb_preset_id'], 0) for orb in eligible)
    pool = [orb for orb in eligible if usage.get(orb['orb_preset_id'], 0) == least_used]
    orb = pool[_choice(len(pool), SELECTION_POLICY, 'preset', world_seed, 0, body_id)]
    identity = orb['orb_preset_id']
    usage[identity] = usage.get(identity, 0) + 1
    return orb, surface_seed(world_seed, orb)
