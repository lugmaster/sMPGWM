"""Single-cluster generator. No legacy generation formats are accepted."""
import hashlib
import json
import math
import random

from cluster_layout import place_systems
from orb_selection import VARIANT_COUNT, select, select_frame, validate_member_weights

SIZES = ('small', 'medium', 'large', 'ultra_large')
SYSTEM_SIZES = ('ultra_large', 'large', 'medium', 'small')
RADII = dict(zip(SIZES, (8, 14, 22, 32)))
MOON_TO_PLANET_RADIUS_RATIO = 0.27
SUN_CORE_RADII = dict(zip(SIZES, (36, 52, 72, 96)))
# PixelPlanets reserves additional texture space around star cores and ringed gas planets.
SUN_SPRITE_EXTENTS = {'star': 2, 'gas_giant_2': 3}
FUNCTIONS = ('disk', 'gaussian', 'spiral', 'ring')
GENERATOR_VERSION = 'weighted-static-sun-oriented-cluster-9'
DEFAULTS = {'systems': {s: [1, 2] for s in SYSTEM_SIZES}, 'planets': [2, 6], 'sizes': list(SIZES),
            'moons': {s: [0, 2] for s in SIZES}, 'function': 'disk', 'margin': 0}


def encode(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'), allow_nan=False).encode()


def validate(settings):
    if set(settings) != set(DEFAULTS):
        raise ValueError('Expected the new cluster settings schema')
    def interval(value, minimum, maximum):
        if not isinstance(value, list) or len(value) != 2 or any(type(v) is not int for v in value) or not minimum <= value[0] <= value[1] <= maximum:
            raise ValueError(f'Count ranges must be ordered integers in {minimum}..{maximum}')
    system_ranges = settings['systems']
    if not isinstance(system_ranges, dict) or set(system_ranges) != set(SYSTEM_SIZES):
        raise ValueError('Supply solar-system count ranges for ultra large, large, medium, and small')
    for value in system_ranges.values():
        interval(value, 0, 100)
    if sum(value[0] for value in system_ranges.values()) < 1:
        raise ValueError('At least one solar-system size must have a minimum count of 1 or more')
    if sum(value[1] for value in system_ranges.values()) > 100:
        raise ValueError('Solar-system maximum counts must total at most 100')
    interval(settings['planets'], 0, 30)
    if not isinstance(settings['sizes'], list) or not settings['sizes'] or any(s not in SIZES for s in settings['sizes']) or len(set(settings['sizes'])) != len(settings['sizes']):
        raise ValueError('Choose distinct allowed planet sizes')
    if not isinstance(settings['moons'], dict) or set(settings['moons']) != set(SIZES):
        raise ValueError('Supply moon ranges for every planet size')
    for value in settings['moons'].values():
        interval(value, 0, 10)
    if settings['function'] not in FUNCTIONS:
        raise ValueError('Unknown cluster function')
    margin = settings['margin']
    if type(margin) not in (float, int) or not math.isfinite(margin) or not 0 <= margin <= 100000:
        raise ValueError('Margin must be finite and in 0..100000')


def generate(collection, settings, seed):
    validate(settings)
    member_weights = collection.get('member_weights', {})
    validate_member_weights(member_weights, {orb['orb_preset_id'] for orb in collection['orb_presets']})
    member_sizes = collection.get('member_sizes')
    if not isinstance(member_sizes, dict) or set(member_sizes) != {orb['orb_preset_id'] for orb in collection['orb_presets']}:
        raise ValueError('Collection must define size types for every member')
    for sizes in member_sizes.values():
        if (not isinstance(sizes, list) or any(size not in SIZES for size in sizes)
                or len(sizes) != len(set(sizes))):
            raise ValueError('Invalid collection member size types')
    if type(seed) is not int or not -(2**53) < seed < 2**53:
        raise ValueError('Seed must be a safe integer')
    inputs = encode([collection, settings, seed])
    identity = hashlib.sha256(GENERATOR_VERSION.encode() + b'\0' + inputs).hexdigest()
    rng = random.Random(int(hashlib.sha256(inputs).hexdigest(), 16))
    bodies, systems = [], []
    presets = sorted(collection['orb_presets'], key=lambda p: p['orb_preset_id'])
    frame_usage = {}
    def body(role, size, x, y, parent, system, usage):
        index = len(bodies)
        avoid_preset = bodies[parent]['preset'] if role == 'moons' else None
        preset, resolved_seed = select(presets, member_sizes, role, size, seed, index, usage, avoid_preset, member_weights)
        radius = RADII[size]
        if role == 'suns':
            radius = SUN_CORE_RADII[size] * SUN_SPRITE_EXTENTS.get(preset['scene_type'], 1)
        elif role == 'moons':
            radius = bodies[parent]['radius'] * MOON_TO_PLANET_RADIUS_RATIO
        bodies.append({'id': index, 'parent': parent, 'system': system, 'role': role, 'size': size,
                       'x': x, 'y': y, 'radius': radius, 'preset': preset['orb_preset_id'],
                       'preset_name': preset['name'], 'scene_type': preset['scene_type'],
                       'color_preset_id': preset['color_preset_id'], 'surface_seed': resolved_seed,
                       'frame_index': select_frame(preset['orb_preset_id'], seed, index, frame_usage)})
        return index
    system_sizes = []
    for size in SYSTEM_SIZES:
        system_sizes.extend([size] * rng.randint(*settings['systems'][size]))
    count = len(system_sizes)
    for i, system_size in enumerate(system_sizes):
        system_usage = {}
        sun = body('suns', system_size, 0, 0, -1, i, system_usage)
        radius = bodies[sun]['radius']
        orbit = bodies[sun]['radius'] + 24
        for _ in range(rng.randint(*settings['planets'])):
            size = rng.choice([s for s in SIZES if s in settings['sizes']])
            moons = rng.randint(*settings['moons'][size])
            extent = RADII[size] + (36 + 22 * moons if moons else 0)
            orbit += extent + 30
            angle = rng.random() * math.tau
            x, y = orbit * math.cos(angle), orbit * math.sin(angle)
            planet = body('planets', size, x, y, sun, i, system_usage)
            radius = max(radius, orbit + bodies[planet]['radius'])
            moon_usage = {}
            for m in range(moons):
                a = rng.random() * math.tau
                r = RADII[size] + 28 + 22 * m
                moon = body('moons', size, x + r * math.cos(a), y + r * math.sin(a), planet, i, moon_usage)
                radius = max(radius, orbit + r + bodies[moon]['radius'])
            orbit += extent
        systems.append({'id': i, 'size': system_size, 'sun': sun, 'radius': radius})
    points = []
    for i, system in enumerate(systems):
        t = i * math.pi * (3 - math.sqrt(5))
        f = settings['function']
        if f == 'disk':
            r = math.sqrt(i + 0.5)
            x, y = r * math.cos(t), r * math.sin(t)
        elif f == 'spiral':
            r, t = 1 + i * 0.4, i * 0.8
            x, y = r * math.cos(t), r * math.sin(t)
        elif f == 'ring':
            t = math.tau * i / count
            x, y = count * math.cos(t), count * math.sin(t)
        else:
            x, y = rng.gauss(0, 1), rng.gauss(0, 1)
        points.append((x, y))
    place_systems(systems, points)
    for b in bodies:
        b['x'] += systems[b['system']]['x']
        b['y'] += systems[b['system']]['y']
    margin = settings['margin']
    left = min(system['x'] - system['radius'] for system in systems) - margin
    top = min(system['y'] - system['radius'] for system in systems) - margin
    right = max(system['x'] + system['radius'] for system in systems) + margin
    bottom = max(system['y'] + system['radius'] for system in systems) + margin
    for item in bodies + systems:
        item['x'] -= left
        item['y'] -= top
    for item in bodies:
        if item['role'] == 'suns':
            item.update(rotation_radians=0.0, light_origin=[0.5, 0.5], full_light=True)
        else:
            sun = bodies[systems[item['system']]['sun']]
            dx, dy = sun['x'] - item['x'], sun['y'] - item['y']
            distance = math.hypot(dx, dy)
            item.update(rotation_radians=math.atan2(dy, dx),
                        light_origin=[0.5 + 0.5 * dx / distance, 0.5 + 0.5 * dy / distance], full_light=False)
    return {'format': 'single-cluster-2', 'generator_version': GENERATOR_VERSION,
            'identity': identity, 'seed': seed, 'settings': settings,
            'variant_count': VARIANT_COUNT,
            'collection': collection, 'bounds': [right - left, bottom - top],
            'clusters': [{'id': 0, 'systems': systems}], 'bodies': bodies}
