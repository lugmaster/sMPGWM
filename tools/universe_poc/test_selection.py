import copy
import unittest

from generate import DEFAULTS, SIZES, encode, generate
from orb_selection import select, surface_seed


class SelectionTests(unittest.TestCase):
    def setUp(self):
        self.orbs = []
        for number in range(1, 4):
            self.orbs.append({'orb_preset_id': str(number) * 32, 'name': f'Orb {number}',
                              'scene_type': 'terran_wet', 'seed_salt': 'salt',
                              'body_roles': ['suns', 'planets', 'moons'],
                              'tuples': [{'frame_index': frame, 'color_preset_id': color}
                                         for color in ('red', 'blue') for frame in range(3)]})

        self.member_sizes = {orb['orb_preset_id']: list(SIZES) for orb in self.orbs}

    def test_presets_are_exhausted_before_repeat(self):
        for seed in (0, 1, -42, 2048):
            usage, tuple_usage = {}, {}
            identities = []
            for body_id in range(12):
                orb, _, _ = select(self.orbs, self.member_sizes, 'planets', 'large', seed, body_id, usage, tuple_usage)
                identities.append(orb['orb_preset_id'])
            for start in range(0, 12, 3):
                self.assertEqual(len(set(identities[start:start + 3])), 3)

    def test_tuple_exhaustion_spans_roles_sizes_and_scopes(self):
        tuple_usage = {}
        choices = []
        orb = self.orbs[0]
        for body_id in range(18):
            _, item, resolved_seed = select([orb], self.member_sizes, ('suns', 'planets', 'moons')[body_id % 3],
                                             SIZES[body_id % 4], 42, body_id, {}, tuple_usage)
            choices.append((item['frame_index'], item['color_preset_id']))
            self.assertEqual(resolved_seed, surface_seed(42, orb))
        for start in range(0, 18, 6):
            self.assertEqual(len(set(choices[start:start + 6])), 6)

    def test_selection_respects_eligibility_and_missing_coverage(self):
        self.orbs[0]['body_roles'] = ['moons']
        self.member_sizes[self.orbs[1]['orb_preset_id']] = ['small']
        empty = copy.deepcopy(self.orbs[2])
        empty['orb_preset_id'] = '4' * 32
        empty['tuples'] = []
        orbs = self.orbs + [empty]
        self.member_sizes[empty['orb_preset_id']] = list(SIZES)
        usage, tuple_usage = {}, {}
        for body_id in range(10):
            orb, _, _ = select(orbs, self.member_sizes, 'planets', 'large', 1, body_id, usage, tuple_usage)
            self.assertEqual(orb['orb_preset_id'], self.orbs[2]['orb_preset_id'])
        with self.assertRaisesRegex(ValueError, 'planets recipe for large'):
            select(self.orbs[:2], self.member_sizes, 'planets', 'large', 1, 0, {}, {})

    def test_container_order_and_display_names_do_not_change_choices(self):
        reordered = copy.deepcopy(self.orbs[::-1])
        for orb in reordered:
            orb['name'] = 'Renamed'
            orb['tuples'].reverse()
        first_usage, second_usage, first_tuples, second_tuples = {}, {}, {}, {}
        for body_id in range(30):
            first = select(self.orbs, self.member_sizes, 'planets', 'small', 123, body_id, first_usage, first_tuples)
            second = select(reordered, self.member_sizes, 'planets', 'small', 123, body_id, second_usage, second_tuples)
            self.assertEqual(first[0]['orb_preset_id'], second[0]['orb_preset_id'])
            self.assertEqual(first[1:], second[1:])

    def test_surface_seed_matches_saved_recipe_policy(self):
        self.assertEqual(surface_seed(42, self.orbs[0]), 706855012)
        self.assertNotEqual(surface_seed(42, self.orbs[0]), surface_seed(43, self.orbs[0]))
        self.assertNotEqual(surface_seed(42, self.orbs[0]), surface_seed(42, self.orbs[1]))
        changed = copy.deepcopy(self.orbs[0])
        changed['seed_salt'] = 'changed'
        self.assertNotEqual(surface_seed(42, self.orbs[0]), surface_seed(42, changed))

    def test_same_orbs_can_have_different_sizes_in_different_collections(self):
        original = copy.deepcopy(self.orbs)
        first = {orb['orb_preset_id']: [] for orb in self.orbs}
        second = copy.deepcopy(first)
        first[self.orbs[0]['orb_preset_id']] = ['large']
        second[self.orbs[1]['orb_preset_id']] = ['large']
        a, _, _ = select(self.orbs, first, 'planets', 'large', 42, 0, {}, {})
        b, _, _ = select(self.orbs, second, 'planets', 'large', 42, 0, {}, {})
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
                self.assertEqual({body['preset'] for body in moons}, expected)
        seeds = {}
        variants = {}
        for body in result['bodies']:
            identity = body['preset']
            self.assertEqual(body['surface_seed'], seeds.setdefault(identity, body['surface_seed']))
            variants.setdefault(identity, []).append((body['tuple']['frame_index'], body['tuple']['color_preset_id']))
        for sequence in variants.values():
            for start in range(0, len(sequence), 6):
                self.assertEqual(len(set(sequence[start:start + 6])), len(sequence[start:start + 6]))


if __name__ == '__main__':
    unittest.main()
