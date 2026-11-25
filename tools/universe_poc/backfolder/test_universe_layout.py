"""Occupied system borders and varied connected compounds under frozen v3 rules."""

from copy import deepcopy
from itertools import product
from math import isqrt
import unittest
from unittest.mock import patch

from layout import iter_bodies
from preset_store import digest, encode
from universe_layout import (generate_universe_layout, occupied_envelope, validate_universe_layout,
                                pair_gap, _attract_small, _nearest_parent)
from universe_settings import ABUNDANCES, DEFAULT_SETTINGS, MAX_SEED, SIZE_ORDER, resolve_config


class UniverseLayoutTests(unittest.TestCase):
    def settings(self, **changes):
        return {**DEFAULT_SETTINGS, 'generator_version': 'universe-v3', **changes}

    def test_current_layout_vectors(self):
        expected = {
            'small': 'eed7212b1eadb4f6dc3879651e508d58597de7b3eadeeb49d0656d89bf802dd7',
            'medium': '4b8722b2feaf3420e67900ddad1676bcc2b90326f6f57cc7b51c2a9c3f36da40',
            'large': '1a1b0c6913d0a1f66376cbf56343ec53155b1869b6354da47bcc97362aa87b29',
        }
        for size, checksum in expected.items():
            settings = self.settings(universe_size=size, planets='average', moons='average',
                                     small_systems='average', placement='clustered')
            self.assertEqual(checksum, digest(encode(generate_universe_layout(settings, 123))))

    def test_all_settings_combinations_and_seeded_replay(self):
        for size, planets, moons, smalls, placement in product(
                ('small', 'medium', 'large'), (*ABUNDANCES, 'random'), (*ABUNDANCES, 'random'),
                (*ABUNDANCES, 'random'), ('clustered', 'isolated')):
            settings = self.settings(universe_size=size, planets=planets, moons=moons,
                                     small_systems=smalls, placement=placement)
            with self.subTest(settings=settings):
                world = generate_universe_layout(settings, 20261122)
                validate_universe_layout(world, settings)
                systems = world['systems']
                self.assertEqual(world['left_world'], min(v['x'] - v['system_radius_world'] for v in systems))
                self.assertEqual(world['top_world'], min(v['y'] - v['system_radius_world'] for v in systems))
                self.assertEqual(world['left_world'] + world['width_world'],
                                 max(v['x'] + v['system_radius_world'] for v in systems))
                self.assertEqual(world['top_world'] + world['height_world'],
                                 max(v['y'] + v['system_radius_world'] for v in systems))
                self.assertGreaterEqual(world['small_system_count'], world['small_system_minimum'])
        settings = self.settings(universe_size='large', planets='random', moons='random', small_systems='random')
        first = generate_universe_layout(settings, 42)
        generate_universe_layout(settings, 43)
        self.assertEqual(first, generate_universe_layout(settings, 42))

    def test_border_tracks_actual_last_planet_and_actual_moons(self):
        smaller_than_cap = False
        for seed in range(12):
            settings = self.settings(universe_size='large', planets='random', moons='random')
            world = generate_universe_layout(settings, seed)
            config = resolve_config(settings, seed)
            for system in world['systems']:
                geometry = config['size_sets'][system['size_set']]
                last = system['planets'][-1]
                expected = last['orbit_radius_world'] + occupied_envelope(last) + geometry['system_padding_world']
                self.assertEqual(expected, system['system_radius_world'])
                smaller_than_cap |= expected < geometry['system_radius_world']
                for planet in system['planets']:
                    expected_envelope = (planet['diameter_world'] + 1) // 2
                    if planet['moons']:
                        moon = planet['moons'][-1]
                        expected_envelope = moon['orbit_radius_world'] + (moon['diameter_world'] + 1) // 2
                    self.assertEqual(expected_envelope + 2, planet['envelope_radius_world'])
        self.assertTrue(smaller_than_cap)

    def test_sizes_and_orbits_remain_fixed_when_populations_change(self):
        reference = {}
        radii = {}
        for abundance in ABUNDANCES:
            settings = self.settings(universe_size='large', planets=abundance, moons=abundance)
            world = generate_universe_layout(settings, 17)
            for system in world['systems']:
                radii.setdefault(system['id'], set()).add(system['system_radius_world'])
                for body in iter_bodies(system):
                    values = body['diameter_world'], body.get('orbit_radius_world')
                    self.assertEqual(reference.setdefault(body['id'], values), values)
        self.assertTrue(all(len(values) == 3 for values in radii.values()))

    def test_larger_system_spacing_and_direct_small_attachment(self):
        for strategy in ('clustered', 'isolated'):
            settings = self.settings(universe_size='large', small_systems='many', placement=strategy)
            for seed in range(12):
                world = generate_universe_layout(settings, seed)
                config = resolve_config(settings, seed)
                universe = config['universe']
                for index, system in enumerate(world['systems']):
                    for other in world['systems'][:index]:
                        gap = pair_gap(system, other, universe, clustered=strategy == 'clustered')
                        needed = system['system_radius_world'] + other['system_radius_world'] + gap
                        self.assertGreaterEqual((system['x'] - other['x'])**2 + (system['y'] - other['y'])**2, needed**2)
                    if strategy != 'clustered' or system['size_set'] != 'small':
                        continue
                    parent = next(other for other in world['systems'] if other['id'] == system['attraction_parent_id'])
                    self.assertIn(parent['size_set'], ('medium', 'large', 'ultra_large'))
                    self.assertEqual(system['cluster_index'], parent['cluster_index'])
                    gap = isqrt((system['x'] - parent['x'])**2 + (system['y'] - parent['y'])**2) - system['system_radius_world'] - parent['system_radius_world']
                    self.assertGreaterEqual(gap, 3500)
                    self.assertLessEqual(gap, 24000)
                    tiers = ('medium',) if parent['size_set'] == 'medium' else ('large', 'ultra_large')
                    peers = [other for other in world['systems'] if other['cluster_index'] == system['cluster_index'] and other['size_set'] in tiers]
                    self.assertEqual(parent['id'], _nearest_parent(system['x'], system['y'], peers)['id'])
                if strategy == 'isolated':
                    self.assertTrue(all('attraction_parent_id' not in system for system in world['systems']))

    def test_pair_gap_handles_ultra_large_and_keeps_other_pairs_unchanged(self):
        universe = resolve_config(self.settings(), 1)['universe']
        first = {'size_set': 'medium', 'cluster_index': 0}
        second = {'size_set': 'large', 'cluster_index': 0}
        self.assertEqual(14000, pair_gap(first, second, universe))
        second['size_set'] = 'ultra_large'
        self.assertEqual(14000, pair_gap(first, second, universe))
        first['size_set'] = 'large'
        self.assertEqual(36000, pair_gap(first, second, universe))
        first['size_set'] = 'small'
        self.assertEqual(3500, pair_gap(first, second, universe))
        first['cluster_index'] = 1
        self.assertEqual(18000, pair_gap(first, second, universe))

    def test_small_prefers_medium_and_falls_back_to_large_when_medium_blocked(self):
        config = resolve_config(self.settings(universe_size='large'), 7)
        config['universe']['cluster_spread_world'] = 400000
        medium = {'id': 'M01', 'size_set': 'medium', 'cluster_index': 0, 'x': 0, 'y': 0, 'system_radius_world': 1000}
        large = {'id': 'L01', 'size_set': 'large', 'cluster_index': 0, 'x': 100000, 'y': 0, 'system_radius_world': 2000}
        small = {'id': 'S01', 'size_set': 'small', 'cluster_index': 0, 'anchor_id': 'L01', 'system_radius_world': 500}
        neighbors = [large, medium]
        bounds = (-200000, -200000, 200000, 200000)
        self.assertTrue(_attract_small(small, neighbors, neighbors, bounds, config, 7, 0))
        self.assertEqual('M01', small['attraction_parent_id'])
        preferred_limit = small['system_radius_world'] + medium['system_radius_world'] + config['universe']['small_preferred_gap_world']
        self.assertLessEqual(small['x']**2 + small['y']**2, preferred_limit**2)
        with patch('universe_layout._fits_cluster', side_effect=lambda x, y, *args: x*x+y*y > preferred_limit**2):
            self.assertTrue(_attract_small(small, neighbors, neighbors, bounds, config, 7, 0))
        self.assertEqual('M01', small['attraction_parent_id'])
        self.assertGreater(small['x']**2 + small['y']**2, preferred_limit**2)
        with patch('universe_layout._fits_cluster', side_effect=lambda x, y, *args: x*x+y*y > 60000**2):
            self.assertTrue(_attract_small(small, neighbors, neighbors, bounds, config, 7, 0))
        self.assertEqual('L01', small['attraction_parent_id'])

    def test_crowded_single_medium_keeps_minimum_with_direct_outer_ring(self):
        settings = self.settings(universe_size='small', planets='random', moons='random', small_systems='random')
        world = generate_universe_layout(settings, 4)
        self.assertGreaterEqual(world['small_system_count'], 6)
        parent = world['systems'][0]
        gaps = []
        for system in world['systems'][1:]:
            self.assertEqual(parent['id'], system['attraction_parent_id'])
            gaps.append(isqrt((system['x'] - parent['x'])**2 + (system['y'] - parent['y'])**2)
                        - system['system_radius_world'] - parent['system_radius_world'])
        self.assertGreater(max(gaps), 7500)
        self.assertLessEqual(max(gaps), 24000)

    def test_boundaries_and_sparse_dense_profiles(self):
        for size, strategy, seed in product(('small', 'medium', 'large'), ('clustered', 'isolated'), (0, MAX_SEED)):
            for abundance in ('few', 'many'):
                settings = self.settings(universe_size=size, placement=strategy, planets=abundance,
                                         moons=abundance, small_systems='many')
                with self.subTest(settings=settings, seed=seed):
                    generate_universe_layout(settings, seed)

    def test_small_system_reduction_preserves_minimum(self):
        import universe_layout
        settings = self.settings(small_systems='many')
        seed = next(seed for seed in range(100) if resolve_config(settings, seed)['small_system_target'] > 10)
        original = universe_layout._place_clustered

        def constrained(systems, config, seed, retry):
            if sum(system['size_set'] == 'small' for system in systems) > config['small_system_range'][0]:
                return False
            return original(systems, config, seed, retry)

        with patch.object(universe_layout, '_place_clustered', constrained):
            world = generate_universe_layout(settings, seed)
        self.assertEqual(10, world['small_system_count'])
        with patch.object(universe_layout, '_place_clustered', return_value=False):
            with self.assertRaisesRegex(ValueError, 'minimum'):
                generate_universe_layout(settings, seed)

    def test_validator_rejects_reserved_empty_outer_lanes(self):
        settings = self.settings(planets='few', moons='few')
        world = generate_universe_layout(settings, 2)
        mutated = deepcopy(world)
        mutated['systems'][0]['system_radius_world'] += 5000
        with self.assertRaisesRegex(ValueError, 'last occupied'):
            validate_universe_layout(mutated, settings)


if __name__ == '__main__':
    unittest.main()
