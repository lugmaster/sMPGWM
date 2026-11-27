import copy
import math
import unittest
from cluster_layout import SYSTEM_GAP, place_systems
from generate import DEFAULTS, FUNCTIONS, SIZES, SUN_CORE_RADII, encode, generate
from serve import collection


class GenerationTests(unittest.TestCase):
    def setUp(self):
        self.collection = collection('398829fe02475f66ba9c01b3a00d8c91')
        self.settings = copy.deepcopy(DEFAULTS)

    def assert_trimmed_system_bounds(self, result):
        systems = result['clusters'][0]['systems']
        margin = result['settings']['margin']
        for axis, bound in zip(('x', 'y'), result['bounds']):
            self.assertAlmostEqual(min(system[axis] - system['radius'] for system in systems), margin)
            self.assertAlmostEqual(max(system[axis] + system['radius'] for system in systems), bound - margin)

    def test_functions_and_repeatability(self):
        for function in FUNCTIONS:
            self.settings['function'] = function
            a = generate(self.collection, self.settings, 42)
            self.assertEqual(encode(a), encode(generate(self.collection, self.settings, 42)))
            self.assertEqual(a['format'], 'single-cluster-2')
            self.assertEqual(len(a['clusters']), 1)
            systems = a['clusters'][0]['systems']
            self.assertTrue(4 <= len(systems) <= 8)
            for system in systems:
                self.assertEqual(a['bodies'][system['sun']]['size'], system['size'])
                planets = [b for b in a['bodies'] if b['system'] == system['id'] and b['role'] == 'planets']
                self.assertTrue(2 <= len(planets) <= 6)
                for other in systems[:system['id']]:
                    self.assertGreater(math.hypot(system['x']-other['x'], system['y']-other['y']), system['radius']+other['radius'])
            self.assert_trimmed_system_bounds(a)

    def test_exact_counts_and_sizes(self):
        counts = {size: [0, 0] for size in SIZES}
        counts['medium'] = [1, 1]
        self.settings.update(systems=counts, planets=[3, 3], sizes=['large'], margin=50)
        self.settings['moons']['large'] = [2, 2]
        a = generate(self.collection, self.settings, -8)
        self.assertEqual(sum(b['role']=='planets' for b in a['bodies']), 3)
        self.assertEqual(sum(b['role']=='moons' for b in a['bodies']), 6)
        self.assertTrue(all(b['size']=='large' for b in a['bodies'] if b['role']=='planets'))
        self.assert_trimmed_system_bounds(a)

    def test_exact_mixed_system_counts(self):
        expected = {'ultra_large': 2, 'large': 0, 'medium': 3, 'small': 1}
        self.settings['systems'] = {size: [count, count] for size, count in expected.items()}
        for function in FUNCTIONS:
            with self.subTest(function=function):
                self.settings['function'] = function
                result = generate(self.collection, self.settings, 7)
                systems = result['clusters'][0]['systems']
                self.assertEqual(len(systems), sum(expected.values()))
                for size, count in expected.items():
                    self.assertEqual(sum(system['size'] == size for system in systems), count)
                for system in systems:
                    sun = result['bodies'][system['sun']]
                    self.assertEqual(sun['role'], 'suns')
                    self.assertEqual(sun['size'], system['size'])
                    self.assertEqual(sun['system'], system['id'])

    def test_moon_size_and_radius_follow_each_parent_category(self):
        self.settings['planets'] = [2, 2]
        self.settings['moons'] = {size: [2, 2] for size in SIZES}
        planet_radii, moon_radii = {}, {}
        for size in SIZES:
            with self.subTest(size=size):
                self.settings['systems'] = {tier: [0, 0] for tier in SIZES}
                self.settings['systems'][size] = [1, 1]
                self.settings['sizes'] = [size]
                result = generate(self.collection, self.settings, 17)
                moons = [body for body in result['bodies'] if body['role'] == 'moons']
                self.assertEqual(len(moons), 4)
                for moon in moons:
                    parent = result['bodies'][moon['parent']]
                    sun = result['bodies'][parent['parent']]
                    self.assertEqual(sun['role'], 'suns')
                    self.assertEqual(sun['size'], size)
                    self.assertEqual(parent['role'], 'planets')
                    self.assertEqual(parent['size'], size)
                    self.assertEqual(moon['size'], parent['size'])
                    self.assertGreater(SUN_CORE_RADII[sun['size']], parent['radius'])
                    self.assertGreater(parent['radius'], moon['radius'])
                    self.assertAlmostEqual(moon['radius'] / parent['radius'], 0.27)
                    self.assertIn(size, self.collection['member_sizes'][moon['preset']])
                    planet_radii[size] = parent['radius']
                    moon_radii[size] = moon['radius']
        self.assertGreater(moon_radii['ultra_large'], planet_radii['small'])

    def test_system_ranges_across_seeds(self):
        self.settings['systems'] = {'ultra_large': [0, 2], 'large': [1, 3],
                                    'medium': [2, 4], 'small': [0, 0]}
        for function in FUNCTIONS:
            self.settings['function'] = function
            for seed in (-25, 0, 19, 2048):
                with self.subTest(function=function, seed=seed):
                    result = generate(self.collection, self.settings, seed)
                    self.assertEqual(encode(result), encode(generate(self.collection, self.settings, seed)))
                    systems = result['clusters'][0]['systems']
                    for size, (minimum, maximum) in self.settings['systems'].items():
                        count = sum(system['size'] == size for system in systems)
                        self.assertGreaterEqual(count, minimum)
                        self.assertLessEqual(count, maximum)

    def test_single_size_systems(self):
        self.settings['planets'] = [0, 0]
        for size in SIZES:
            with self.subTest(size=size):
                self.settings['systems'] = {s: [0, 0] for s in SIZES}
                self.settings['systems'][size] = [1, 1]
                result = generate(self.collection, self.settings, 0)
                self.assertEqual(len(result['clusters'][0]['systems']), 1)
                self.assertEqual(result['clusters'][0]['systems'][0]['size'], size)
                self.assertEqual(len(result['bodies']), 1)
                self.assertEqual(result['bodies'][0]['size'], size)
                self.assert_trimmed_system_bounds(result)
                self.assertEqual(result['bounds'], [2 * result['bodies'][0]['radius']] * 2)

    def test_invalid_system_counts(self):
        invalid = [[4, 8], {}, {size: [0, 0] for size in SIZES},
                   {size: [0, 1] for size in SIZES},
                   {size: [1, 26] for size in SIZES}]
        missing = copy.deepcopy(DEFAULTS['systems'])
        del missing['small']
        invalid.append(missing)
        extra = copy.deepcopy(DEFAULTS['systems'])
        extra['unknown'] = [1, 1]
        invalid.append(extra)
        for interval in ([2, 1], [-1, 1], [1, 101], [1.0, 2], [True, 2], [1], '1,2'):
            counts = copy.deepcopy(DEFAULTS['systems'])
            counts['large'] = interval
            invalid.append(counts)
        for counts in invalid:
            with self.subTest(counts=counts):
                self.settings['systems'] = counts
                with self.assertRaises(ValueError):
                    generate(self.collection, self.settings, 1)

    def test_missing_sun_size_coverage(self):
        self.settings['systems'] = {size: [0, 0] for size in SIZES}
        self.settings['systems']['ultra_large'] = [1, 1]
        self.settings['planets'] = [0, 0]
        for preset in self.collection['orb_presets']:
            sizes = self.collection['member_sizes'][preset['orb_preset_id']]
            if 'suns' in preset['body_roles'] and 'ultra_large' in sizes:
                sizes.remove('ultra_large')
        with self.assertRaisesRegex(ValueError, 'ultra_large'):
            generate(self.collection, self.settings, 1)

    def test_missing_collection_coverage(self):
        with self.assertRaises(ValueError):
            generate({'orb_presets': []}, DEFAULTS, 1)

    def test_orientation_and_lighting_follow_the_system_sun(self):
        self.settings['planets'] = [2, 2]
        self.settings['moons'] = {size: [2, 2] for size in SIZES}
        result = generate(self.collection, self.settings, 17)
        self.assertEqual(result['variant_count'], 9)
        self.assertNotIn('animation', result)
        moon_directions_differ = False
        for body in result['bodies']:
            if body['role'] == 'suns':
                self.assertTrue(body['full_light'])
                self.assertEqual(body['light_origin'], [0.5, 0.5])
                continue
            sun = result['bodies'][result['clusters'][0]['systems'][body['system']]['sun']]
            dx, dy = sun['x'] - body['x'], sun['y'] - body['y']
            distance = math.hypot(dx, dy)
            self.assertFalse(body['full_light'])
            self.assertAlmostEqual(body['rotation_radians'], math.atan2(dy, dx))
            self.assertAlmostEqual(body['light_origin'][0], .5 + .5 * dx / distance)
            self.assertAlmostEqual(body['light_origin'][1], .5 + .5 * dy / distance)
            if body['role'] == 'moons':
                parent = result['bodies'][body['parent']]
                parent_angle = math.atan2(parent['y'] - body['y'], parent['x'] - body['x'])
                moon_directions_differ |= abs(parent_angle - body['rotation_radians']) > .01
        self.assertTrue(moon_directions_differ)

    def assert_connected_packing(self, systems):
        neighbors = [[] for _ in systems]
        for i, system in enumerate(systems):
            self.assertTrue(math.isfinite(system['x']))
            self.assertTrue(math.isfinite(system['y']))
            for j in range(i):
                other = systems[j]
                distance = math.hypot(system['x'] - other['x'], system['y'] - other['y'])
                contact = system['radius'] + other['radius'] + SYSTEM_GAP
                self.assertGreaterEqual(distance, contact - 1e-6)
                if abs(distance - contact) <= 1e-6:
                    neighbors[i].append(j)
                    neighbors[j].append(i)
        visited, pending = {0}, [0]
        while pending:
            for index in neighbors[pending.pop()]:
                if index not in visited:
                    visited.add(index)
                    pending.append(index)
        self.assertEqual(len(visited), len(systems), 'System envelopes must form one compact connected group')

    def test_six_system_cluster_compactness(self):
        counts = {'ultra_large': 0, 'large': 1, 'medium': 2, 'small': 3}
        self.settings['systems'] = {size: [count, count] for size, count in counts.items()}
        for function in FUNCTIONS:
            self.settings['function'] = function
            for seed in (1, 42, 2048):
                with self.subTest(function=function, seed=seed):
                    result = generate(self.collection, self.settings, seed)
                    self.assertEqual(encode(result), encode(generate(self.collection, self.settings, seed)))
                    systems = result['clusters'][0]['systems']
                    self.assertEqual(len(systems), 6)
                    self.assert_connected_packing(systems)
                    bodies = result['bodies']
                    for i, body in enumerate(bodies):
                        for other in bodies[:i]:
                            if body['system'] != other['system']:
                                distance = math.hypot(body['x'] - other['x'], body['y'] - other['y'])
                                self.assertGreaterEqual(distance, body['radius'] + other['radius'] + SYSTEM_GAP - 1e-6)
                    self.assert_trimmed_system_bounds(result)

    def test_orbital_sweeps_fit_systems_and_trimmed_universe(self):
        self.settings['systems'] = {'ultra_large': [0, 0], 'large': [1, 1],
                                    'medium': [2, 2], 'small': [3, 3]}
        self.settings['planets'] = [2, 2]
        self.settings['moons'] = {size: [2, 2] for size in SIZES}
        directions = [(math.cos(i * math.pi / 4), math.sin(i * math.pi / 4)) for i in range(8)]
        for function in FUNCTIONS:
            self.settings['function'] = function
            for seed in (1, 42, 2048):
                for margin in (0, 50):
                    self.settings['margin'] = margin
                    with self.subTest(function=function, seed=seed, margin=margin):
                        result = generate(self.collection, self.settings, seed)
                        self.assert_trimmed_system_bounds(result)
                        bodies = result['bodies']
                        systems = result['clusters'][0]['systems']

                        def assert_contained(x, y, radius, system):
                            self.assertLessEqual(math.hypot(x - system['x'], y - system['y']) + radius,
                                                 system['radius'] + 1e-6)
                            for position, bound in zip((x, y), result['bounds']):
                                self.assertGreaterEqual(position - radius, margin - 1e-6)
                                self.assertLessEqual(position + radius, bound - margin + 1e-6)

                        for planet in bodies:
                            if planet['role'] != 'planets':
                                continue
                            sun = bodies[planet['parent']]
                            system = systems[planet['system']]
                            orbit = math.hypot(planet['x'] - sun['x'], planet['y'] - sun['y'])
                            moons = [body for body in bodies if body['parent'] == planet['id']]
                            for dx, dy in directions:
                                px, py = sun['x'] + orbit * dx, sun['y'] + orbit * dy
                                assert_contained(px, py, planet['radius'], system)
                                for moon in moons:
                                    moon_orbit = math.hypot(moon['x'] - planet['x'], moon['y'] - planet['y'])
                                    for mx, my in directions:
                                        assert_contained(px + moon_orbit * mx, py + moon_orbit * my,
                                                         moon['radius'], system)

    def test_sun_only_bounds_include_margin(self):
        self.settings.update(systems={size: [0, 0] for size in SIZES}, planets=[0, 0], margin=37)
        self.settings['systems']['small'] = [1, 1]
        result = generate(self.collection, self.settings, 17)
        self.assert_trimmed_system_bounds(result)
        sun = result['bodies'][0]
        self.assertEqual(result['bounds'], [2 * (sun['radius'] + 37)] * 2)

    def test_degenerate_cluster_points(self):
        cases = (
            ([10, 20, 30, 40], [(0, 0), (1e-12, -1e-12), (1, 2), (-1, 1)]),
            ([10, 20, 30, 40], [(3, -2)] * 4),
            ([0.01, 10000, 1, 100], [(0, 0), (0, 0), (1e-12, 0), (2, -3)]),
            ([15], [(100, -200)]),
        )
        for radii, points in cases:
            with self.subTest(radii=radii, points=points):
                systems = [{'id': i, 'radius': radius} for i, radius in enumerate(radii)]
                repeated = copy.deepcopy(systems)
                place_systems(systems, points)
                place_systems(repeated, points)
                self.assertEqual(systems, repeated)
                self.assertEqual([system['id'] for system in systems], list(range(len(radii))))
                self.assertEqual([system['radius'] for system in systems], radii)
                self.assert_connected_packing(systems)


if __name__ == '__main__':
    unittest.main()
