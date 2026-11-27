import copy
import unittest

from generate import DEFAULTS, SIZES, encode, generate
from orb_selection import select, surface_seed


class SelectionTests(unittest.TestCase):
    def setUp(self):
        self.orbs = []
        for number in range(1, 4):
            self.orbs.append({'orb_preset_id': str(number) * 32, 'name': f'Orb {number}',
                              'scene_type': 'terran_wet', 'color_preset_id': 'red',
                              'body_roles': ['suns', 'planets', 'moons']})

        self.member_sizes = {orb['orb_preset_id']: list(SIZES) for orb in self.orbs}

    def test_collection_weights_control_occurrences(self):
        weights = {orb['orb_preset_id']: weight for orb, weight in zip(self.orbs, (1, 3, 6))}
        usage = {}
        for body_id in range(10000):
            select(self.orbs, self.member_sizes, 'planets', 'large', 42, body_id, usage,
                   member_weights=weights)
        for orb, expected in zip(self.orbs, (1000, 3000, 6000)):
            self.assertAlmostEqual(usage[orb['orb_preset_id']], expected, delta=150)

    def test_short_moon_groups_do_not_exclude_lower_weights(self):
        weights = {orb['orb_preset_id']: weight for orb, weight in zip(self.orbs, (3, 4, 5))}
        counts = dict.fromkeys(weights, 0)
        for group in range(1000):
            usage = {}
            for offset in range(2):
                orb, _ = select(self.orbs, self.member_sizes, 'moons', 'small', 1,
                                group * 2 + offset, usage, member_weights=weights)
                counts[orb['orb_preset_id']] += 1
        for orb, expected in zip(self.orbs, (500, 2000 / 3, 2500 / 3)):
            self.assertAlmostEqual(counts[orb['orb_preset_id']], expected, delta=80)

    def test_weighted_choices_are_repeatable_and_ignore_container_order(self):
        weights = {orb['orb_preset_id']: weight for orb, weight in zip(self.orbs, (0.5, 1.5, 3))}
        first_usage, second_usage = {}, {}
        for body_id in range(100):
            first = select(self.orbs, self.member_sizes, 'moons', 'small', 42, body_id,
                           first_usage, self.orbs[1]['orb_preset_id'], weights)
            second = select(self.orbs[::-1], self.member_sizes, 'moons', 'small', 42, body_id,
                            second_usage, self.orbs[1]['orb_preset_id'], weights)
            self.assertEqual(first, second)
            self.assertNotEqual(first[0]['orb_preset_id'], self.orbs[1]['orb_preset_id'])

    def test_equal_explicit_weights_keep_existing_exhaustion(self):
        weights = {orb['orb_preset_id']: 3 for orb in self.orbs}
        first_usage, second_usage = {}, {}
        for body_id in range(30):
            first = select(self.orbs, self.member_sizes, 'planets', 'large', 42, body_id, first_usage)
            second = select(self.orbs, self.member_sizes, 'planets', 'large', 42, body_id, second_usage,
                            member_weights=weights)
            self.assertEqual(first, second)

    def test_invalid_weights_are_rejected(self):
        from orb_selection import validate_member_weights
        identity = self.orbs[0]['orb_preset_id']
        for value in (0, -1, True, '3', float('nan'), float('inf'), 1000001):
            with self.subTest(value=value), self.assertRaises(ValueError):
                validate_member_weights({identity: value}, {identity})
        with self.assertRaises(ValueError):
            validate_member_weights({'unknown': 1}, {identity})

    def test_presets_are_exhausted_before_repeat(self):
        for seed in (0, 1, -42, 2048):
            usage = {}
            identities = []
            for body_id in range(12):
                orb, _ = select(self.orbs, self.member_sizes, 'planets', 'large', seed, body_id, usage)
                identities.append(orb['orb_preset_id'])
            for start in range(0, 12, 3):
                self.assertEqual(len(set(identities[start:start + 3])), 3)

    def test_selection_respects_eligibility_and_missing_coverage(self):
        self.orbs[0]['body_roles'] = ['moons']
        self.member_sizes[self.orbs[1]['orb_preset_id']] = ['small']
        empty = copy.deepcopy(self.orbs[2])
        empty['orb_preset_id'] = '4' * 32
        empty['color_preset_id'] = ''
        orbs = self.orbs + [empty]
        self.member_sizes[empty['orb_preset_id']] = list(SIZES)
        usage = {}
        for body_id in range(10):
            orb, _ = select(orbs, self.member_sizes, 'planets', 'large', 1, body_id, usage)
            self.assertEqual(orb['orb_preset_id'], self.orbs[2]['orb_preset_id'])
        with self.assertRaisesRegex(ValueError, 'planets recipe for large'):
            select(self.orbs[:2], self.member_sizes, 'planets', 'large', 1, 0, {})

    def test_container_order_and_display_names_do_not_change_choices(self):
        reordered = copy.deepcopy(self.orbs[::-1])
        for orb in reordered:
            orb['name'] = 'Renamed'
        first_usage, second_usage = {}, {}
        for body_id in range(30):
            first = select(self.orbs, self.member_sizes, 'planets', 'small', 123, body_id, first_usage)
            second = select(reordered, self.member_sizes, 'planets', 'small', 123, body_id, second_usage)
            self.assertEqual(first[0]['orb_preset_id'], second[0]['orb_preset_id'])
            self.assertEqual(first[1:], second[1:])

    def test_surface_seed_is_deterministic_per_world_and_preset(self):
        self.assertEqual(surface_seed(42, self.orbs[0]), surface_seed(42, self.orbs[0]))
        self.assertNotEqual(surface_seed(42, self.orbs[0]), surface_seed(43, self.orbs[0]))
        self.assertNotEqual(surface_seed(42, self.orbs[0]), surface_seed(42, self.orbs[1]))

    def test_same_orbs_can_have_different_sizes_in_different_collections(self):
        original = copy.deepcopy(self.orbs)
        first = {orb['orb_preset_id']: [] for orb in self.orbs}
        second = copy.deepcopy(first)
        first[self.orbs[0]['orb_preset_id']] = ['large']
        second[self.orbs[1]['orb_preset_id']] = ['large']
        a, _ = select(self.orbs, first, 'planets', 'large', 42, 0, {})
        b, _ = select(self.orbs, second, 'planets', 'large', 42, 0, {})
        self.assertEqual(a['orb_preset_id'], self.orbs[0]['orb_preset_id'])
        self.assertEqual(b['orb_preset_id'], self.orbs[1]['orb_preset_id'])
        self.assertEqual(self.orbs, original)

    def test_generated_system_and_moon_groups_use_all_presets(self):
        settings = copy.deepcopy(DEFAULTS)
        settings.update(systems={size: [0, 0] for size in SIZES}, planets=[5, 5], sizes=['small'],
                        moons={size: [3, 3] for size in SIZES})
        settings['systems']['small'] = [2, 2]
        collection = {'orb_presets': self.orbs, 'member_sizes': self.member_sizes}
        result = generate(collection, settings, 42)
        self.assertEqual(encode(result), encode(generate(collection, settings, 42)))
        expected = {orb['orb_preset_id'] for orb in self.orbs}
        for system in result['clusters'][0]['systems']:
            primary = [body for body in result['bodies']
                       if body['system'] == system['id'] and body['role'] != 'moons']
            for start in (0, 3):
                self.assertEqual({body['preset'] for body in primary[start:start + 3]}, expected)
            for planet in primary[1:]:
                moons = [body for body in result['bodies'] if body['parent'] == planet['id']]
                self.assertEqual({body['preset'] for body in moons}, expected - {planet['preset']})
                self.assertEqual(len({body['preset'] for body in moons[:2]}), 2)
        seeds = set()
        for body in result['bodies']:
            self.assertEqual(body['color_preset_id'], 'red')
            self.assertNotIn('tuple', body)
            seeds.add(body['surface_seed'])
        self.assertEqual(len(seeds), len(self.orbs))

    def test_moons_never_reuse_the_parent_planet_preset(self):
        settings = copy.deepcopy(DEFAULTS)
        settings.update(systems={size: [1, 1] for size in SIZES}, planets=[4, 4],
                        moons={size: [4, 4] for size in SIZES})
        collection = {'orb_presets': self.orbs, 'member_sizes': self.member_sizes}
        for seed in (0, 1, -42, 2048):
            result = generate(collection, settings, seed)
            moons = [body for body in result['bodies'] if body['role'] == 'moons']
            self.assertEqual(len(moons), 48)
            for moon in moons:
                parent = result['bodies'][moon['parent']]
                self.assertNotEqual(moon['preset'], parent['preset'])
                self.assertIn(moon['size'], self.member_sizes[moon['preset']])

    def test_moon_alternative_preference_respects_roles_and_sizes(self):
        parent = self.orbs[0]['orb_preset_id']
        self.orbs[1]['body_roles'] = ['planets']
        self.member_sizes[self.orbs[2]['orb_preset_id']] = ['large']
        fallback, _ = select(self.orbs, self.member_sizes, 'moons', 'small', 42, 1, {}, parent)
        self.assertEqual(fallback['orb_preset_id'], parent)
        self.member_sizes[self.orbs[2]['orb_preset_id']] = ['small']
        orb, _ = select(self.orbs, self.member_sizes, 'moons', 'small', 42, 1,
                        {parent: 0, self.orbs[2]['orb_preset_id']: 9}, parent)
        self.assertEqual(orb['orb_preset_id'], self.orbs[2]['orb_preset_id'])
        self.member_sizes[self.orbs[2]['orb_preset_id']] = ['large']
        self.orbs[0]['body_roles'] = ['planets']
        with self.assertRaisesRegex(ValueError, 'moons recipe for small'):
            select(self.orbs, self.member_sizes, 'moons', 'small', 42, 1, {}, parent)

    def test_generation_falls_back_when_only_parent_preset_is_eligible_for_moons(self):
        settings = copy.deepcopy(DEFAULTS)
        settings.update(systems={size: [0, 0] for size in SIZES}, planets=[1, 1], sizes=['small'],
                        moons={size: [1, 1] for size in SIZES})
        settings['systems']['small'] = [1, 1]
        orb = self.orbs[0]
        collection = {'orb_presets': [orb], 'member_sizes': {orb['orb_preset_id']: list(SIZES)}}
        result = generate(collection, settings, 42)
        self.assertEqual(len(result['bodies']), 3)
        moon = result['bodies'][2]
        self.assertEqual(moon['role'], 'moons')
        self.assertEqual(moon['preset'], result['bodies'][moon['parent']]['preset'])

    def test_nine_variants_are_exhausted_across_sizes_roles_and_systems(self):
        settings = copy.deepcopy(DEFAULTS)
        settings.update(systems={size: [1, 1] for size in SIZES}, planets=[10, 10],
                        moons={size: [1, 1] for size in SIZES})
        collection = {'orb_presets': self.orbs, 'member_sizes': self.member_sizes}
        result = generate(collection, settings, 27)
        self.assertEqual(encode(result), encode(generate(collection, settings, 27)))
        self.assertNotEqual([body['frame_index'] for body in result['bodies']],
                            [body['frame_index'] for body in generate(collection, settings, 28)['bodies']])
        for orb in self.orbs:
            bodies = [body for body in result['bodies'] if body['preset'] == orb['orb_preset_id']]
            self.assertGreater(len({body['size'] for body in bodies}), 1)
            self.assertGreater(len({body['role'] for body in bodies}), 1)
            self.assertGreater(len({body['system'] for body in bodies}), 1)
            self.assertEqual({body['surface_seed'] for body in bodies}, {surface_seed(27, orb)})
            for start in range(0, len(bodies), 9):
                group = bodies[start:start + 9]
                self.assertEqual(len({body['frame_index'] for body in group}), len(group))


if __name__ == '__main__':
    unittest.main()
