"""Versioned, portable universe choices and fixed physical dimensions."""

import hashlib
from math import isqrt


GENERATOR_VERSION = 'universe-v3'
SIZE_ORDER = ('ultra_large', 'large', 'medium', 'small')
ABUNDANCES = ('few', 'average', 'many')
DEFAULT_SETTINGS = {'generator_version': GENERATOR_VERSION, 'universe_size': 'medium',
                    'planets': 'average', 'moons': 'average',
                    'small_systems': 'average', 'placement': 'clustered'}
PLANETS = {'few': (2, 3), 'average': (4, 6), 'many': (7, 9)}
MOONS = {'few': (0, 1), 'average': (1, 2), 'many': (2, 4)}
SMALL_SYSTEMS = {
    'small': {'few': (2, 3), 'average': (4, 5), 'many': (6, 8)},
    'medium': {'few': (4, 6), 'average': (7, 9), 'many': (10, 12)},
    'large': {'few': (6, 9), 'average': (10, 14), 'many': (15, 20)},
}
POPULATIONS = {'small': (0, 0, 1), 'medium': (0, 1, 2), 'large': (1, 3, 5)}
BODY_DIMENSIONS = {
    'ultra_large': (10000, 1800, 360, 400, 120, 800),
    'large': (5000, 1400, 280, 350, 100, 500),
    'medium': (3500, 900, 180, 250, 70, 400),
    'small': (2000, 550, 110, 150, 45, 300),
}
MAX_SEED = 2**53 - 1


def validate_seed(seed):
    if type(seed) is not int or not 0 <= seed <= MAX_SEED:
        raise ValueError(f'Seed must be an integer from 0 to {MAX_SEED}.')


def validate_settings(settings):
    if not isinstance(settings, dict) or set(settings) != set(DEFAULT_SETTINGS):
        raise ValueError('Generation settings require exactly generator_version, universe_size, planets, '
                         'moons, small_systems and placement.')
    if any(not isinstance(value, str) for value in settings.values()):
        raise ValueError('Generation settings choices must be strings.')
    if settings['generator_version'] != GENERATOR_VERSION:
        raise ValueError('Unsupported universe generator version; saved rules cannot be silently replaced.')
    if settings['universe_size'] not in POPULATIONS:
        raise ValueError('Universe size must be small, medium or large.')
    for name in ('planets', 'moons', 'small_systems'):
        if settings[name] not in (*ABUNDANCES, 'random'):
            raise ValueError(f'{name} must be random, few, average or many.')
    if settings['placement'] not in ('clustered', 'isolated'):
        raise ValueError('Placement must be clustered or isolated.')


def draw(seed, label, minimum, maximum, version=GENERATOR_VERSION):
    """SHA-256 rejection sampling, with an explicit language-independent encoding."""
    if version != GENERATOR_VERSION:
        raise ValueError('Unsupported generation random stream.')
    span = maximum - minimum + 1
    limit = 2**64 - 2**64 % span
    counter = 0
    while True:
        data = f'{GENERATOR_VERSION}\n{seed}\n{label}\n{counter}'.encode('utf-8')
        number = int.from_bytes(hashlib.sha256(data).digest()[:8], 'big')
        if number < limit:
            return minimum + number % span
        counter += 1


def abundance(seed, label, choice, version=GENERATOR_VERSION):
    return ABUNDANCES[draw(seed, label + '/abundance', 0, 2, version)] if choice == 'random' else choice


def quantize_radius(value):
    return (value + 64) // 65 * 65


def fixed_geometry(size):
    sun, planet, moon, planet_gap, moon_gap, padding = BODY_DIMENSIONS[size]
    moon_first = quantize_radius(planet // 2 + moon // 2 + moon_gap + 2)
    moon_step = quantize_radius(moon + moon_gap + 2)
    moon_orbits = [moon_first + index * moon_step for index in range(4)]
    envelope = moon_orbits[-1] + moon // 2 + 2
    planet_first = quantize_radius(sun // 2 + envelope + planet_gap + 2)
    planet_step = quantize_radius(envelope * 2 + planet_gap + 2)
    planet_orbits = [planet_first + index * planet_step for index in range(9)]
    return {'sun_diameter_world': sun, 'planet_diameter_world': planet, 'moon_diameter_world': moon,
            'planet_orbits_world': planet_orbits, 'moon_orbits_world': moon_orbits,
            'planet_envelope_world': envelope,
            'system_radius_world': planet_orbits[-1] + envelope + padding,
            'orbit_gap_world': planet_gap, 'moon_orbit_gap_world': moon_gap,
            'orbit_jitter_world': 0, 'system_padding_world': padding}


def resolve_config(settings, seed):
    validate_settings(settings)
    validate_seed(seed)
    size = settings['universe_size']
    small_abundance = abundance(seed, 'small_systems', settings['small_systems'])
    small_range = SMALL_SYSTEMS[size][small_abundance]
    target = draw(seed, 'small_systems/count', *small_range)
    capacity = SMALL_SYSTEMS[size]['many' if settings['small_systems'] == 'random'
                                   else settings['small_systems']][1]
    size_sets = {}
    area = 0
    for index, tier in enumerate(SIZE_ORDER):
        geometry = fixed_geometry(tier)
        count = target if tier == 'small' else POPULATIONS[size][index]
        geometry.update(count=count,
                        planet_count=list(PLANETS[settings['planets']]) if settings['planets'] != 'random' else [2, 9],
                        moon_count=list(MOONS[settings['moons']]) if settings['moons'] != 'random' else [0, 4])
        maximum_planets = geometry['planet_count'][1]
        maximum_moons = geometry['moon_count'][1]
        geometry['planet_envelope_world'] = (geometry['moon_orbits_world'][maximum_moons - 1]
                                             + geometry['moon_diameter_world'] // 2 + 2)
        geometry['system_radius_world'] = (geometry['planet_orbits_world'][maximum_planets - 1]
                                           + geometry['planet_envelope_world']
                                           + geometry['system_padding_world'])
        size_sets[tier] = geometry
        area += (capacity if tier == 'small' else count) * geometry['system_radius_world']**2
    # Reserve the chosen abundance's maximum lanes; seed changes cannot shrink a tier.
    raw_width = isqrt(area * 24) + 1
    unit = (raw_width + 3839) // 3840 * 240
    width, height = 16 * unit, 9 * unit
    return {'seed': seed, 'layout_count': 1, 'generator_version': GENERATOR_VERSION,
            'small_system_range': list(small_range), 'small_system_target': target,
            'small_system_abundance': small_abundance,
            'preview': {'scale_divisor': unit // 240, 'chunk_size_world': 4000,
                        'draw_grid': False, 'draw_orbits': True, 'draw_system_bounds': False,
                        'draw_clusters': settings['placement'] == 'clustered', 'draw_quadrants': False},
            'universe': {'width_world': width, 'height_world': height,
                         'minimum_system_gap_world': 3500, 'cluster_gap_world': 18000,
                         'edge_margin_world': width // 20, 'placement_attempts': 512,
                         'arrangement_attempts': 128, 'local_neighbor_gap_world': 9500,
                         'cluster_shape_variation_percent': 65, 'cluster_spread_world': width // 2,
                         'medium_large_gap_world': 14000, 'large_large_gap_world': 36000,
                         'small_preferred_gap_world': 7500, 'small_neighbor_gap_world': 24000,
                         'larger_system_neighbor_gap_world': 24000}, 'size_sets': size_sets}
