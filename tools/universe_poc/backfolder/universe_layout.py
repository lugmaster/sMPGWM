"""Integer-only world geometry for the versioned universe settings.

Port DIRECTIONS verbatim: coordinates use exact rational unit vectors with a
denominator of 65; rotations use the stored millidegrees. Keep the hash stream,
integer division, candidate enumeration and tie ordering unchanged in a game
port. The golden vectors in test_universe_layout.py pin universe-v3 behavior.
"""

from fractions import Fraction
from math import isqrt

from layout import iter_bodies, trim_layout, validate_trim
from universe_settings import (MOONS, PLANETS, SIZE_ORDER, abundance as _abundance,
                               draw as _draw, quantize_radius, resolve_config)

GENERATOR_VERSION = "universe-v3"

def draw(seed, label, minimum, maximum):
    return _draw(seed, label, minimum, maximum, version=GENERATOR_VERSION)

def abundance(seed, label, choice):
    return _abundance(seed, label, choice, version=GENERATOR_VERSION)


# Rational unit directions: every point lies exactly on a radius divisible by 65.
_QUADRANT = ((65, 0, 0), (63, 16, 14250), (60, 25, 22620), (56, 33, 30510),
           (52, 39, 36870), (39, 52, 53130), (33, 56, 59490),
           (25, 60, 67380), (16, 63, 75750))
DIRECTIONS = tuple((x if quarter == 0 else -y if quarter == 1 else -x if quarter == 2 else y,
                    y if quarter == 0 else x if quarter == 1 else -y if quarter == 2 else -x,
                    angle + quarter * 90000)
                   for quarter in range(4) for x, y, angle in _QUADRANT)


def angle_degrees(dx, dy):
    """Nearest fixed direction; decimal strings define numeric inputs exactly."""
    x = dx if type(dx) is int else Fraction(str(dx))
    y = dy if type(dy) is int else Fraction(str(dy))
    best = max(range(len(DIRECTIONS)), key=lambda index: x * DIRECTIONS[index][0] + y * DIRECTIONS[index][1])
    return DIRECTIONS[best][2] / 1000


def _point(radius, direction):
    x, y, angle = DIRECTIONS[direction]
    return radius * x // 65, radius * y // 65, angle


def _body(identity, kind, size, diameter, x, y, parent, rotation):
    return {'id': identity, 'kind': kind, 'size_set': size, 'diameter_world': diameter,
            'x': x, 'y': y, 'parent_id': parent, 'rotation_degrees': rotation}


def _populate(system, geometry, settings, seed):
    identity, size = system['id'], system['size_set']
    sun_id = identity + '/sun'
    system['sun'] = _body(sun_id, 'sun', size, geometry['sun_diameter_world'], 0, 0, None,
                          draw(seed, sun_id + '/rotation', 0, 359))
    system['planets'] = []
    planet_abundance = abundance(seed, identity + '/planets', settings['planets'])
    system['planet_abundance'] = planet_abundance
    for index in range(draw(seed, identity + '/planets/count', *PLANETS[planet_abundance])):
        planet_id = f'{identity}/planet_{index + 1:02d}'
        orbit = geometry['planet_orbits_world'][index]
        direction = draw(seed, planet_id + '/direction', 0, len(DIRECTIONS) - 1)
        x, y, angle = _point(orbit, direction)
        planet = _body(planet_id, 'planet', size, geometry['planet_diameter_world'], x, y, sun_id,
                       ((angle + 180000) % 360000) / 1000)
        moon_abundance = abundance(seed, planet_id + '/moons', settings['moons'])
        planet.update(orbit_radius_world=orbit, envelope_radius_world=geometry['planet_envelope_world'],
                      moon_abundance=moon_abundance, moons=[])
        for moon_index in range(draw(seed, planet_id + '/moons/count', *MOONS[moon_abundance])):
            moon_id = f'{planet_id}/moon_{moon_index + 1:02d}'
            moon_orbit = geometry['moon_orbits_world'][moon_index]
            mx, my, _ = _point(moon_orbit, draw(seed, moon_id + '/direction', 0, len(DIRECTIONS) - 1))
            moon = _body(moon_id, 'moon', size, geometry['moon_diameter_world'], x + mx, y + my,
                         planet_id, angle_degrees(-x - mx, -y - my))
            moon['orbit_radius_world'] = moon_orbit
            planet['moons'].append(moon)
        planet['envelope_radius_world'] = occupied_envelope(planet)
        system['planets'].append(planet)
    system['system_radius_world'] = occupied_radius(system, geometry)


def _distance_squared(x, y, other):
    return (x - other['x'])**2 + (y - other['y'])**2


def _fits(x, y, radius, bounds, placed, gap):
    left, top, right, bottom = bounds
    if x - radius < left or x + radius > right or y - radius < top or y + radius > bottom:
        return False
    return all(_distance_squared(x, y, other) >= (radius + other['system_radius_world'] + gap)**2
               for other in placed)


def _bounds(config):
    universe = config['universe']
    hw = universe['width_world'] // 2 - universe['edge_margin_world']
    hh = universe['height_world'] // 2 - universe['edge_margin_world']
    return -hw, -hh, hw, hh


QUADRANTS = (('northwest', -1, -1), ('northeast', 1, -1),
             ('southwest', -1, 1), ('southeast', 1, 1))


def occupied_envelope(planet):
    outer = (planet['diameter_world'] + 1) // 2
    for moon in planet['moons']:
        outer = max(outer, moon['orbit_radius_world'] + (moon['diameter_world'] + 1) // 2)
    return outer + 2


def occupied_radius(system, geometry):
    outer = (system['sun']['diameter_world'] + 1) // 2
    for planet in system['planets']:
        outer = max(outer, planet['orbit_radius_world'] + occupied_envelope(planet))
    return outer + geometry['system_padding_world']


def _shuffle(values, seed, label):
    values = list(values)
    for index in range(len(values) - 1, 0, -1):
        other = draw(seed, f'{label}/{index}', 0, index)
        values[index], values[other] = values[other], values[index]
    return values


def _assign_clusters(systems, seed):
    anchors = [system for system in systems if system['size_set'] in ('ultra_large', 'large')]
    if not anchors:
        anchors = systems[:1]
    anchors = _shuffle(anchors, seed, 'clusters/anchors')
    quadrants = _shuffle(QUADRANTS, seed, 'clusters/quadrants')
    anchor_ids = {system['id'] for system in anchors}
    for index, anchor in enumerate(anchors):
        anchor.update(cluster_index=index, anchor_id=anchor['id'], quadrant=quadrants[index][0])
    allocation = _shuffle(range(len(anchors)), seed, 'clusters/medium_allocation')
    medium_index = 0
    for system in systems:
        if system['id'] in anchor_ids:
            continue
        if system['size_set'] == 'small':
            index = draw(seed, f'clusters/{system["id"]}/allocation', 0, len(anchors) - 1)
        else:
            index = allocation[medium_index % len(anchors)]
            medium_index += 1
        system.update(cluster_index=index, anchor_id=anchors[index]['id'], quadrant=anchors[index]['quadrant'])
    return anchors


def pair_gap(system, other, universe, clustered=True):
    gap = universe['minimum_system_gap_world']
    if clustered and system['cluster_index'] != other['cluster_index']:
        gap = max(gap, universe['cluster_gap_world'])
    large = ('large', 'ultra_large')
    first, second = system['size_set'], other['size_set']
    if first in large and second in large:
        gap = max(gap, universe['large_large_gap_world'])
    elif (first == 'medium' and second in large) or (second == 'medium' and first in large):
        gap = max(gap, universe['medium_large_gap_world'])
    return gap


def _fits_cluster(x, y, system, bounds, placed, universe, clustered=True):
    radius = system['system_radius_world']
    if not _fits(x, y, radius, bounds, (), 0):
        return False
    for other in placed:
        gap = pair_gap(system, other, universe, clustered)
        if _distance_squared(x, y, other) < (radius + other['system_radius_world'] + gap)**2:
            return False
    return True


def neighbor_gap(system, other, universe):
    if 'small' in (system['size_set'], other['size_set']):
        return universe['small_neighbor_gap_world']
    if pair_gap(system, other, universe) >= universe['medium_large_gap_world']:
        return universe['larger_system_neighbor_gap_world']
    return universe['local_neighbor_gap_world']


def _nearest_parent(x, y, parents):
    return min(parents, key=lambda parent: (isqrt(_distance_squared(x, y, parent))
                                            - parent['system_radius_world'], parent['id']))


def _attract_small(system, neighbors, placed, bounds, config, seed, retry):
    universe = config['universe']
    radius = system['system_radius_world']
    left, top, right, bottom = bounds
    label = f'placement/{retry}/{system["id"]}/attraction'
    probe_x = draw(seed, label + '/probe/x', left + radius, right - radius)
    probe_y = draw(seed, label + '/probe/y', top + radius, bottom - radius)
    anchor = next(other for other in neighbors if other['id'] == system['anchor_id'])
    for tiers in (('medium',), ('large', 'ultra_large')):
        parents = [other for other in neighbors if other['size_set'] in tiers]
        parents.sort(key=lambda parent: (isqrt(_distance_squared(probe_x, probe_y, parent))
                                         - parent['system_radius_world'], parent['id']))
        minimum_gap = universe['minimum_system_gap_world']
        for maximum_gap in (universe['small_preferred_gap_world'], universe['small_neighbor_gap_world']):
            for parent in parents:
                choices = []
                offset = draw(seed, label + '/' + parent['id'] + '/direction', 0, len(DIRECTIONS) - 1)
                for attempt in range(len(DIRECTIONS) * 4):
                    direction = (attempt + offset) % len(DIRECTIONS)
                    gap = draw(seed, f'{label}/{parent["id"]}/{maximum_gap}/{attempt}/gap',
                               minimum_gap, maximum_gap - 65)
                    distance = quantize_radius(radius + parent['system_radius_world'] + gap)
                    dx, dy, _ = _point(distance, direction)
                    x, y = parent['x'] + dx, parent['y'] + dy
                    if (_distance_squared(x, y, anchor) > universe['cluster_spread_world']**2
                            or not _fits_cluster(x, y, system, bounds, placed, universe)
                            or _nearest_parent(x, y, parents)['id'] != parent['id']):
                        continue
                    score = (x - probe_x)**2 + (y - probe_y)**2
                    choices.append((score, attempt, x, y))
                if choices:
                    choices.sort()
                    choice = draw(seed, label + '/choice', 0, min(3, len(choices)) - 1)
                    _, _, x, y = choices[choice]
                    system.update(x=x, y=y, attraction_parent_id=parent['id'])
                    return True
            minimum_gap = maximum_gap
    return False


def _place_clustered(systems, config, seed, retry):
    universe = config['universe']
    bounds = _bounds(config)
    _, _, right, bottom = bounds
    anchors = _assign_clusters(systems, seed)
    placed = []
    anchor_ids = {anchor['id'] for anchor in anchors}
    ordered = sorted(anchors, key=lambda item: (SIZE_ORDER.index(item['size_set']), -item['system_radius_world'], item['id']))
    for anchor in ordered:
        radius = anchor['system_radius_world']
        _, sx, sy = next(quadrant for quadrant in QUADRANTS if quadrant[0] == anchor['quadrant'])
        max_x, max_y = right - radius, bottom - radius
        if max_x < 1 or max_y < 1:
            return False
        for attempt in range(universe['placement_attempts']):
            label = f'placement/{retry}/{anchor["id"]}/anchor/{attempt}'
            x = sx * draw(seed, label + '/x', 1, max_x)
            y = sy * draw(seed, label + '/y', 1, max_y)
            if _fits_cluster(x, y, anchor, bounds, placed, universe):
                anchor.update(x=x, y=y)
                placed.append(anchor)
                break
        else:
            return False
    anchor_positions = {anchor['id']: anchor for anchor in anchors}
    for tier in SIZE_ORDER:
        members = sorted((system for system in systems if system['size_set'] == tier and system['id'] not in anchor_ids),
                         key=lambda item: (-item['system_radius_world'], item['id']))
        for system in members:
            radius = system['system_radius_world']
            anchor = anchor_positions[system['anchor_id']]
            neighbors = [other for other in placed if other['cluster_index'] == system['cluster_index']]
            if tier == 'small':
                if not _attract_small(system, neighbors, placed, bounds, config, seed, retry):
                    return False
                placed.append(system)
                continue
            choices = []
            orientation = draw(seed, f'placement/{retry}/cluster/{system["cluster_index"]}/orientation', 0, len(DIRECTIONS) - 1)
            ox, oy, _ = DIRECTIONS[orientation]
            for attempt in range(universe['placement_attempts']):
                label = f'placement/{retry}/{system["id"]}/member/{attempt}'
                neighbor = neighbors[draw(seed, label + '/neighbor', 0, len(neighbors) - 1)]
                direction = draw(seed, label + '/direction', 0, len(DIRECTIONS) - 1)
                gap = draw(seed, label + '/gap', pair_gap(system, neighbor, universe),
                           neighbor_gap(system, neighbor, universe) - 65)
                distance = quantize_radius(radius + neighbor['system_radius_world'] + gap)
                dx, dy, _ = _point(distance, direction)
                x, y = neighbor['x'] + dx, neighbor['y'] + dy
                anchor_distance = isqrt(_distance_squared(x, y, anchor))
                if (_distance_squared(x, y, anchor) > universe['cluster_spread_world']**2
                        or not _fits_cluster(x, y, system, bounds, placed, universe)):
                    continue
                vx, vy, _ = DIRECTIONS[direction]
                shape = vx * oy - vy * ox
                score = anchor_distance * (100000 + universe['cluster_shape_variation_percent'] * 300 * shape // (65 * 65))
                choices.append((score, attempt, x, y))
                if len(choices) == 12:
                    break
            if not choices:
                return False
            choices.sort()
            choice = draw(seed, f'placement/{retry}/{system["id"]}/choice', 0, min(3, len(choices)) - 1)
            _, _, x, y = choices[choice]
            system.update(x=x, y=y)
            placed.append(system)
    return True


def _place_isolated(systems, config, seed, retry):
    bounds = _bounds(config)
    placed = []
    for index, system in enumerate(systems):
        radius = system['system_radius_world']
        system.update(cluster_index=index, anchor_id=system['id'])
        left, top, right, bottom = bounds
        left, top, right, bottom = left + radius, top + radius, right - radius, bottom - radius
        if left > right or top > bottom:
            return False
        candidates = []
        for row in range(11):
            for column in range(17):
                x = left + (right - left) * column // 16
                y = top + (bottom - top) * row // 10
                candidates.append((x, y))
        for attempt in range(64):
            label = f'placement/{retry}/{system["id"]}/{attempt}'
            candidates.append((draw(seed, label + '/x', left, right), draw(seed, label + '/y', top, bottom)))
        if not placed:
            label = f'placement/{retry}/{system["id"]}/first'
            x = draw(seed, label + '/x', left // 3, right // 3)
            y = draw(seed, label + '/y', top // 3, bottom // 3)
        else:
            best = None
            for candidate_index, (cx, cy) in enumerate(candidates):
                if not _fits_cluster(cx, cy, system, bounds, placed, config['universe'], clustered=False):
                    continue
                clearance = min(isqrt(_distance_squared(cx, cy, other)) - radius - other['system_radius_world']
                                for other in placed)
                score = (clearance, -candidate_index, cx, cy)
                if best is None or score > best:
                    best = score
            if best is None:
                return False
            _, _, x, y = best
        system.update(x=x, y=y, cluster_index=index, anchor_id=system['id'])
        placed.append(system)
    return True


def generate_universe_layout(settings, seed):
    config = resolve_config(settings, seed)
    systems = []
    for size in SIZE_ORDER:
        geometry = config['size_sets'][size]
        for index in range(geometry['count']):
            system = {'id': f'{size[0].upper()}{index + 1:02d}', 'size_set': size, 'x': 0, 'y': 0,
                      'system_radius_world': geometry['system_radius_world']}
            _populate(system, geometry, settings, seed)
            systems.append(system)
    minimum, _ = config['small_system_range']
    target = config['small_system_target']
    strategy = _place_clustered if settings['placement'] == 'clustered' else _place_isolated
    retries = config['universe']['arrangement_attempts']
    total_retries = 0
    for small_count in range(target, minimum - 1, -1):
        selected = systems[:len(systems) - target + small_count]
        for retry in range(retries):
            if strategy(selected, config, seed, retry):
                break
            total_retries += 1
        else:
            continue
        systems = selected
        break
    else:
        raise ValueError('No valid layout fits the required small-system minimum in the versioned space budget.')
    cluster_count = max(system['cluster_index'] for system in systems) + 1
    clusters = []
    for index in range(cluster_count):
        member = next(system for system in systems if system['cluster_index'] == index)
        clusters.append({'index': index, 'quadrant': 'isolated' if settings['placement'] == 'isolated'
                         else member['quadrant'], 'anchor_id': member['anchor_id'], 'member_ids': [],
                         'population': {size: 0 for size in SIZE_ORDER}})
    for system in systems:
        cluster = clusters[system['cluster_index']]
        cluster['member_ids'].append(system['id'])
        cluster['population'][system['size_set']] += 1
        system['quadrant'] = cluster['quadrant']
        anchor = next(other for other in systems if other['id'] == system['anchor_id'])
        system['world_center_distance_world'] = isqrt(system['x']**2 + system['y']**2)
        system['anchor_distance_world'] = isqrt(_distance_squared(system['x'], system['y'], anchor))
        for body in iter_bodies(system):
            body['x'] += system['x']
            body['y'] += system['y']
    layout = {'seed': seed, 'generator_version': GENERATOR_VERSION, 'placement': settings['placement'],
              'width_world': config['universe']['width_world'], 'height_world': config['universe']['height_world'],
              'scale_divisor': config['preview']['scale_divisor'], 'systems': systems, 'clusters': clusters,
              'coordinate_convention': 'Integer world units; origin at centre; +x right, +y down.',
              'diameter_convention': 'Full sprite footprint including rings and flares.',
              'placement_restarts': total_retries, 'small_system_target': target,
              'small_system_count': small_count, 'small_system_minimum': minimum,
              'small_system_abundance': config['small_system_abundance'],
              'system_count': len(systems), 'body_count': sum(1 for system in systems for _ in iter_bodies(system))}
    trim_layout(layout)
    validate_universe_layout(layout, settings)
    return layout


def validate_universe_layout(layout, settings):
    config = resolve_config(settings, layout['seed'])
    if layout['generator_version'] != GENERATOR_VERSION or layout['placement'] != settings['placement']:
        raise ValueError('Layout does not match its versioned generation settings.')
    bounds = _bounds(config)
    systems = layout['systems']
    seen = set()
    system_ids = set()
    for index, system in enumerate(systems):
        if system['id'] in system_ids:
            raise ValueError('Duplicate system identity.')
        system_ids.add(system['id'])
        geometry = config['size_sets'][system['size_set']]
        radius = occupied_radius(system, geometry)
        if system['system_radius_world'] != radius:
            raise ValueError('System border must follow its last occupied orbit and moon envelope.')
        if not _fits_cluster(system['x'], system['y'], system, bounds, systems[:index],
                             config['universe'], clustered=settings['placement'] == 'clustered'):
            raise ValueError('System violates world bounds or required pair spacing.')
        for body in iter_bodies(system):
            if body['id'] in seen:
                raise ValueError('Duplicate body identity.')
            seen.add(body['id'])
            if body['diameter_world'] != geometry[body['kind'] + '_diameter_world']:
                raise ValueError('Body diameter differs from its fixed tier.')
            if type(body['x']) is not int or type(body['y']) is not int or body['size_set'] != system['size_set']:
                raise ValueError('Body coordinates and size tier must follow the fixed geometry.')
            available = radius - (body['diameter_world'] + 1) // 2
            if _distance_squared(body['x'], body['y'], system) > available**2:
                raise ValueError('Body extends beyond its system footprint.')
        sun = system['sun']
        if (sun['x'], sun['y']) != (system['x'], system['y']):
            raise ValueError('Sun must remain at system centre.')
        if sun['parent_id'] is not None:
            raise ValueError('A sun cannot have an orbital parent.')
        expected = abundance(layout['seed'], system['id'] + '/planets', settings['planets'])
        if system['planet_abundance'] != expected:
            raise ValueError('Planet abundance differs from the seeded choice.')
        low, high = PLANETS[system['planet_abundance']]
        if not low <= len(system['planets']) <= high:
            raise ValueError('Incorrect planet population.')
        for planet_index, planet in enumerate(system['planets']):
            if planet['parent_id'] != sun['id'] or planet['envelope_radius_world'] != occupied_envelope(planet):
                raise ValueError('Planet parent or moon envelope differs from occupied geometry.')
            orbit = geometry['planet_orbits_world'][planet_index]
            if planet['orbit_radius_world'] != orbit or _distance_squared(planet['x'], planet['y'], sun) != orbit**2:
                raise ValueError('Planet differs from its fixed orbital lane.')
            low, high = MOONS[planet['moon_abundance']]
            if planet['moon_abundance'] != abundance(layout['seed'], planet['id'] + '/moons', settings['moons']):
                raise ValueError('Moon abundance differs from the seeded choice.')
            if not low <= len(planet['moons']) <= high:
                raise ValueError('Incorrect moon population.')
            for moon_index, moon in enumerate(planet['moons']):
                if moon['parent_id'] != planet['id']:
                    raise ValueError('Moon has an incorrect orbital parent.')
                orbit = geometry['moon_orbits_world'][moon_index]
                if moon['orbit_radius_world'] != orbit or _distance_squared(moon['x'], moon['y'], planet) != orbit**2:
                    raise ValueError('Moon differs from its fixed orbital lane.')
    for size in SIZE_ORDER:
        count = sum(system['size_set'] == size for system in systems)
        if size == 'small':
            if not config['small_system_range'][0] <= count <= config['small_system_target']:
                raise ValueError('Small-system population violates its required range.')
            if (layout['small_system_count'] != count or layout['small_system_minimum'] != config['small_system_range'][0]
                    or layout['small_system_target'] != config['small_system_target']):
                raise ValueError('Small-system metadata differs from the selected population.')
        elif count != config['size_sets'][size]['count']:
            raise ValueError('Required larger-system population was changed.')
    if layout['system_count'] != len(systems) or layout['body_count'] != len(seen):
        raise ValueError('Incorrect population metadata.')
    if settings['placement'] == 'clustered':
        quadrants = set()
        for index, cluster in enumerate(layout['clusters']):
            members = [system for system in systems if system['cluster_index'] == index]
            anchors = [system for system in members if system['id'] == cluster['anchor_id']]
            if len(anchors) != 1 or len(cluster['member_ids']) != len(members):
                raise ValueError('Cluster must have one anchor and exact membership.')
            anchor = anchors[0]
            if set(cluster['member_ids']) != {system['id'] for system in members}:
                raise ValueError('Cluster membership metadata differs from layout.')
            _, sx, sy = next(quadrant for quadrant in QUADRANTS if quadrant[0] == cluster['quadrant'])
            if anchor['x'] * sx <= 0 or anchor['y'] * sy <= 0 or cluster['quadrant'] in quadrants:
                raise ValueError('Cluster anchors must occupy distinct assigned quadrants.')
            quadrants.add(cluster['quadrant'])
            connected = {anchor['id']}
            for system in members:
                if (_distance_squared(system['x'], system['y'], anchor) > config['universe']['cluster_spread_world']**2
                        or system['anchor_id'] != anchor['id'] or system['quadrant'] != cluster['quadrant']):
                    raise ValueError('Cluster member exceeds spread or has an incorrect anchor.')
            for _ in members:
                for system in members:
                    for other in members:
                        limit = (system['system_radius_world'] + other['system_radius_world']
                                 + neighbor_gap(system, other, config['universe']))
                        if other['id'] in connected and _distance_squared(system['x'], system['y'], other) <= limit**2:
                            connected.add(system['id'])
            if len(connected) != len(members):
                raise ValueError('Cluster has a disconnected member.')
            for system in members:
                if system['size_set'] != 'small':
                    continue
                parent = next((other for other in members if other['id'] == system.get('attraction_parent_id')), None)
                if parent is None or parent['size_set'] == 'small':
                    raise ValueError('Small systems must attach directly to a medium or larger system.')
                limit = system['system_radius_world'] + parent['system_radius_world'] + config['universe']['small_neighbor_gap_world']
                if _distance_squared(system['x'], system['y'], parent) > limit**2:
                    raise ValueError('Small system drifted away from its attraction parent.')
                tiers = ('medium',) if parent['size_set'] == 'medium' else ('large', 'ultra_large')
                parents = [other for other in members if other['size_set'] in tiers]
                if _nearest_parent(system['x'], system['y'], parents)['id'] != parent['id']:
                    raise ValueError('Small system must use its nearest attraction parent tier.')


    validate_trim(layout)
