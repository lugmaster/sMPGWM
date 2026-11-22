import copy
import tempfile
import unittest
import json
from pathlib import Path

from collection_catalogue import SIZES
from orb_model import bounded_choice, select, select_system, surface_seed, coverage, color_identity, orb_revision, validate_collection, validate_orb, eligible
from recipe_store import RecipeStore
from recipe_service import RecipeService, DEFAULT_COLLECTION_ID, DEFAULT_UNIVERSE_ID


class OrbSelectionTests(unittest.TestCase):
    def setUp(self):
        self.orbs = []
        for index, count in enumerate((1, 2, 9)):
            self.orbs.append({'orb_preset_id': f'{index:032x}', 'name': str(index),
                              'body_roles': ['suns'], 'size_types': ['large'], 'seed_salt': 'salt',
                              'tuples': [{'frame_index': frame, 'color_preset_id': 'palette'} for frame in range(count)]})

    def test_two_stage_selection(self):
        counts = [0, 0, 0]
        for body in range(3000):
            orb, item, seed = select(self.orbs, 'suns', 'large', 1, 0, body)
            expected = bounded_choice(3, 'preset', 1, 0, body)
            self.assertEqual(orb, self.orbs[expected])
            self.assertIn(item, orb['tuples'])
            self.assertEqual(seed, surface_seed(1, orb))
            counts[expected] += 1
        self.assertTrue(all(850 < count < 1150 for count in counts), counts)

    def test_order_and_names_do_not_reseed(self):
        changed = copy.deepcopy(self.orbs[::-1])
        for orb in changed:
            orb['name'] = 'Renamed'
            orb['tuples'].reverse()
        for body in range(100):
            first = select(self.orbs, 'suns', 'large', 12, 0, body)
            second = select(changed, 'suns', 'large', 12, 0, body)
            self.assertEqual(first[0]['orb_preset_id'], second[0]['orb_preset_id'])
            self.assertEqual(first[1:], second[1:])
        self.assertNotEqual(surface_seed(12, changed[0]), surface_seed(13, changed[0]))

    def test_revision_history_and_copy(self):
        with tempfile.TemporaryDirectory() as directory:
            store = RecipeStore(directory, 'orb_collection', lambda content: None)
            identity, destination = 'a' * 32, 'b' * 32
            revision = store.save(identity, 'First', {'orb_presets': self.orbs})
            store.save(identity, 'Renamed', {'orb_presets': []})
            copied = store.copy_revision(identity, revision, destination, 'Copy')
            self.assertEqual(store.load(destination, copied)['content']['orb_presets'], self.orbs)
            self.assertEqual(store.load(identity, revision)['name'], 'First')

    def test_scoped_selection_exhausts_matching_identities_before_each_repeat(self):
        excluded = copy.deepcopy(self.orbs[:2])
        excluded[0].update(orb_preset_id='e' * 32, body_roles=['planets'])
        excluded[1].update(orb_preset_id='f' * 32, size_types=['small'])
        identities = {orb['orb_preset_id'] for orb in self.orbs}
        for world_seed in range(10):
            usage = {}
            chosen = []
            for body in range(18):
                orb, item, resolved = select(self.orbs + excluded, 'suns', 'large', world_seed, 0, body, usage)
                chosen.append(orb['orb_preset_id'])
                self.assertIn(item, orb['tuples'])
                self.assertEqual(resolved, surface_seed(world_seed, orb))
            for start in range(0, len(chosen), 3):
                self.assertEqual(set(chosen[start:start + 3]), identities)
            self.assertEqual(usage, {identity: 6 for identity in identities})

    def test_single_matching_preset_repeats_and_empty_pool_preserves_usage(self):
        usage = {}
        for body in range(5):
            orb, _, _ = select(self.orbs[:1], 'suns', 'large', 12, 0, body, usage)
            self.assertEqual(orb['orb_preset_id'], self.orbs[0]['orb_preset_id'])
        before = usage.copy()
        with self.assertRaisesRegex(ValueError, 'empty pool'):
            select(self.orbs, 'moons', 'large', 12, 0, 'missing', usage)
        self.assertEqual(usage, before)

    @staticmethod
    def system_fixture(identity='system', planet_count=5, moon_count=5):
        sun = {'id': identity + '/sun', 'kind': 'sun', 'size_set': 'large'}
        planets = []
        for index in range(planet_count):
            planet_id = f'{identity}/planet_{index:02d}'
            moons = [{'id': f'{planet_id}/moon_{number:02d}', 'kind': 'moon', 'size_set': 'large'}
                     for number in range(moon_count)]
            planets.append({'id': planet_id, 'kind': 'planet', 'size_set': 'large', 'moons': moons})
        return {'id': identity, 'sun': sun, 'planets': planets}

    def test_system_and_parent_moon_pools_are_independent(self):
        for orb in self.orbs:
            orb['body_roles'] = ['planets', 'moons']
        self.orbs[0]['body_roles'].append('suns')
        system = self.system_fixture()
        selections = list(select_system(self.orbs, system, 19, 0))
        identities = {orb['orb_preset_id'] for orb in self.orbs}
        primary = [orb['orb_preset_id'] for body, orb, _, _ in selections if body['kind'] != 'moon']
        self.assertEqual(primary[0], self.orbs[0]['orb_preset_id'])
        for start in range(0, len(primary), 3):
            self.assertEqual(set(primary[start:start + 3]), identities)
        for planet in system['planets']:
            moons = [orb['orb_preset_id'] for body, orb, _, _ in selections
                     if body['id'].startswith(planet['id'] + '/moon_')]
            self.assertEqual(set(moons[:3]), identities)
            self.assertEqual(len(set(moons[3:])), 2)

        def choices(value):
            return {body['id']: (orb['orb_preset_id'], item, seed)
                    for body, orb, item, seed in select_system(self.orbs, value, 19, 0)}

        expected = choices(system)
        changed = copy.deepcopy(system)
        changed['planets'][0]['moons'] = []
        for body_id, selection in choices(changed).items():
            self.assertEqual(selection, expected[body_id])
        list(select_system(self.orbs, self.system_fixture('unrelated', 9, 7), 19, 0))
        self.assertEqual(choices(system), expected)
        isolated = copy.deepcopy(system)
        isolated['planets'] = isolated['planets'][1:2]
        for body_id, selection in choices(isolated).items():
            if '/moon_' in body_id:
                self.assertEqual(selection, expected[body_id])

    def test_scoped_selection_ignores_names_and_container_order(self):
        for orb in self.orbs:
            orb['body_roles'] = ['suns', 'planets', 'moons']
        system = self.system_fixture()
        changed_system = copy.deepcopy(system)
        changed_system['planets'].reverse()
        for planet in changed_system['planets']:
            planet['moons'].reverse()
        changed_orbs = copy.deepcopy(self.orbs[::-1])
        for orb in changed_orbs:
            orb['name'] = 'Renamed'
            orb['tuples'].reverse()
        first = [(body['id'], orb['orb_preset_id'], item, seed)
                 for body, orb, item, seed in select_system(self.orbs, system, 31, 0)]
        second = [(body['id'], orb['orb_preset_id'], item, seed)
                  for body, orb, item, seed in select_system(changed_orbs, changed_system, 31, 0)]
        self.assertEqual(first, second)

    def test_tuple_exhaustion_is_global_across_systems_and_layouts_per_orb(self):
        orbs = copy.deepcopy(self.orbs[1:])
        for orb in orbs:
            orb['body_roles'] = ['suns', 'planets', 'moons']
            orb['size_types'] = ['large', 'small']
        tuple_usage = {}
        sequences = {orb['orb_preset_id']: [] for orb in orbs}
        observed_roles = set()
        for layout_index in range(2):
            for identity in ('first', 'second', 'third'):
                system = self.system_fixture(identity, 3, 2)
                for number, planet in enumerate(system['planets']):
                    planet['size_set'] = 'small' if number % 2 else 'large'
                    planet['moons'][0]['size_set'] = 'small'
                for body, orb, item, seed in select_system(orbs, system, 27, layout_index, tuple_usage):
                    sequences[orb['orb_preset_id']].append((item['frame_index'], item['color_preset_id']))
                    observed_roles.add(body['kind'])
                    self.assertEqual(seed, surface_seed(27, orb))
        self.assertEqual(observed_roles, {'sun', 'planet', 'moon'})
        for orb in orbs:
            sequence = sequences[orb['orb_preset_id']]
            count = len(orb['tuples'])
            self.assertGreater(len(sequence), count * 2)
            for start in range(0, len(sequence), count):
                cycle = sequence[start:start + count]
                self.assertEqual(len(set(cycle)), len(cycle))
        self.assertEqual(sum(tuple_usage.values()), sum(len(items) for items in sequences.values()))


class RecipeLibraryTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        root = Path(__file__).parent
        self.config = json.loads((root / 'config.json').read_bytes())
        self.config['source_project'] = str(Path(self.folder.name) / 'absent')
        self.config['godot_executable'] = str(Path(self.folder.name) / 'absent.exe')
        self.service = RecipeService(self.folder.name, self.config)
        self.saved = self.service.load_collection(DEFAULT_COLLECTION_ID)

    def test_individual_publication_is_atomic_and_independent(self):
        content = copy.deepcopy(self.saved['content'])
        content['orb_presets'] = content['orb_presets'][:1]
        first = self.service.save_orb('Reusable sun', content)
        identity = first['id']
        header = self.service.orbs.path(identity, 'preset.json').read_bytes()
        invalid = copy.deepcopy(first['content'])
        invalid['orb_presets'][0]['tuples'] = []
        with self.assertRaises(ValueError):
            self.service.save_orb('Invalid', invalid, identity)
        self.assertEqual(header, self.service.orbs.path(identity, 'preset.json').read_bytes())
        copied = self.service.save_orb('Separate sun', first['content'], identity, True)
        self.assertNotEqual(identity, copied['id'])
        self.assertEqual(self.service.load_orb(identity, first['revision']), first)
        self.assertEqual(self.service.load_collection(DEFAULT_COLLECTION_ID), self.saved)
        collection = self.service.save_collection('Portable', first['content'])
        changed = copy.deepcopy(first['content'])
        changed['orb_presets'][0]['tuples'] = changed['orb_presets'][0]['tuples'][:1]
        self.service.save_orb('Updated', changed, identity)
        self.assertEqual(self.service.load_collection(collection['id'])['content'], collection['content'])

    def test_defaults_cover_twelve_cells_without_renderer(self):
        self.assertTrue(self.saved['readiness']['ready'])
        self.assertEqual(sum(len(row) for row in self.saved['readiness']['coverage'].values()), 12)
        self.assertFalse(self.service.bootstrap()['renderer']['ready'])

    def test_missing_pair_is_invalid_even_when_all_roles_and_sizes_exist(self):
        content = copy.deepcopy(self.saved['content'])
        content['orb_presets'][0]['size_types'].remove('small')
        result = self.service.save_collection('Incomplete', content)
        self.assertEqual(result['readiness']['missing'], ['suns/small'])
        self.assertFalse(result['readiness']['ready'])

    def test_empty_tuple_wip_does_not_count(self):
        content = copy.deepcopy(self.saved['content'])
        content['orb_presets'][0]['tuples'] = []
        with self.assertRaisesRegex(ValueError, 'at least one tuple'):
            self.service.save_collection('WIP', content)

    def test_duplicate_palette_aliases_cannot_increase_tuple_weight(self):
        content = copy.deepcopy(self.saved['content'])
        orb = content['orb_presets'][0]
        original = orb['tuples'][0]['color_preset_id']
        alias = copy.deepcopy(content['colors'][original])
        alias['name'] = 'Alias'
        alias['color_preset_id'] = 'alias'
        content['colors']['alias'] = alias
        orb['tuples'].append({'frame_index': 0, 'color_preset_id': 'alias'})
        with self.assertRaisesRegex(ValueError, 'Duplicate frame/color'):
            self.service.save_collection('Duplicate', content)

    def test_invalid_role_layer_and_reference_are_rejected(self):
        for mutation in ('role', 'layer', 'reference', 'identity'):
            content = copy.deepcopy(self.saved['content'])
            orb = content['orb_presets'][0]
            if mutation == 'role':
                orb['body_roles'].append('comets')
            elif mutation == 'layer':
                orb['construction']['layers']['invented'] = True
            elif mutation == 'reference':
                orb['tuples'][0]['color_preset_id'] = 'missing'
            else:
                content['orb_presets'].append(copy.deepcopy(orb))
            with self.assertRaises((ValueError, KeyError)):
                self.service.save_collection('Invalid', content)

    def test_every_scene_allows_every_nonempty_role_and_size_subset(self):
        roles = ('suns', 'planets', 'moons')
        for scene in self.service.types:
            self.assertEqual(set(scene['roles']), set(roles))
            color = {'format_version': 1, 'scene_type': scene['id'], 'name': 'Test palette',
                     'slots': scene['slots'], 'palette_groups': scene['palette_groups'], 'rgba': scene['colors']}
            color['color_preset_id'] = color_identity(color)
            orb = copy.deepcopy(self.saved['content']['orb_presets'][0])
            orb['scene_type'] = scene['id']
            orb['construction'].update(scene=scene['scene'], palette_groups=scene['palette_groups'],
                                       layers={layer['id']: layer['default_enabled'] for layer in scene['layers']})
            orb['tuples'] = [{'frame_index': 0, 'color_preset_id': color['color_preset_id']}]
            for role_mask in range(1, 8):
                orb['body_roles'] = [role for index, role in enumerate(roles) if role_mask & (1 << index)]
                for size_mask in range(1, 16):
                    orb['size_types'] = [size for index, size in enumerate(SIZES) if size_mask & (1 << index)]
                    with self.subTest(scene=scene['id'], roles=role_mask, sizes=size_mask):
                        validate_orb(orb, {color['color_preset_id']: color}, self.service.catalogue)
                        for role in roles:
                            for size in SIZES:
                                self.assertEqual(bool(eligible([orb], role, size)),
                                                 role in orb['body_roles'] and size in orb['size_types'])

    def test_requested_role_combinations_round_trip_without_expanding_coverage(self):
        combinations = (['suns'], ['planets', 'moons'], ['planets'], ['moons'],
                        ['suns', 'planets'], ['suns', 'moons'], ['suns', 'planets', 'moons'])
        for roles in combinations:
            content = copy.deepcopy(self.saved['content'])
            orb = next(orb for orb in content['orb_presets'] if orb['scene_type'] == 'terran_dry')
            orb['body_roles'] = roles
            orb['size_types'] = list(SIZES)
            content['orb_presets'] = [orb]
            saved = self.service.save_collection('Role combination', content)
            loaded = self.service.load_collection(saved['id'], saved['revision'])
            self.assertEqual(loaded['content']['orb_presets'][0]['body_roles'], roles)
            self.assertEqual(loaded['content']['orb_presets'][0]['size_types'], list(SIZES))
            self.assertEqual(len(loaded['readiness']['missing']), (3 - len(roles)) * 4)
            self.assertEqual(loaded['readiness']['ready'], len(roles) == 3)
            for role in roles:
                chosen, _, _ = select(loaded['content']['orb_presets'], role, 'small', 42, 0, 'body')
                self.assertEqual(chosen['orb_preset_id'], orb['orb_preset_id'])

    def test_empty_unknown_and_duplicate_eligibility_sets_are_rejected(self):
        for field, choices in (('body_roles', ([], ['comets'], ['suns', 'suns'])),
                               ('size_types', ([], ['enormous'], ['small', 'small']))):
            for choice in choices:
                content = copy.deepcopy(self.saved['content'])
                content['orb_presets'][0][field] = choice
                with self.subTest(field=field, choice=choice), self.assertRaisesRegex(ValueError, 'eligibility'):
                    self.service.save_collection('Invalid eligibility', content)

    def test_save_as_preserves_semantics_and_history(self):
        result = self.service.save_collection('Copy', self.saved['content'], DEFAULT_COLLECTION_ID, save_as=True)
        self.assertNotEqual(result['id'], DEFAULT_COLLECTION_ID)
        self.assertEqual(result['content']['orb_presets'], self.saved['content']['orb_presets'])
        self.assertEqual(result['content']['colors'], self.saved['content']['colors'])
        changed = copy.deepcopy(result['content']['member_pins'][0]['manifest']['content'])
        changed['orb_presets'][0]['construction']['dither'] = True
        edited = self.service.save_orb('Edited sun', changed)
        members = self.service.add_collection_member(result['content'], edited['id'], edited['revision'], replace=True)
        self.service.save_collection('Edited', members, result['id'])
        self.assertEqual(self.service.load_collection(result['id'], result['revision']), result)

    def test_universe_changes_do_not_dirty_collection(self):
        universe = self.service.load_universe(DEFAULT_UNIVERSE_ID)
        settings = copy.deepcopy(universe['content'])
        settings['moons'] = 'many'
        self.service.save_universe('More moons', settings)
        self.assertEqual(self.service.load_collection(DEFAULT_COLLECTION_ID), self.saved)
        settings['godot_executable'] = 'not portable'
        with self.assertRaises(ValueError):
            self.service.save_universe('Invalid', settings)

    def test_legacy_universe_settings_are_hidden_without_touching_authored_libraries(self):
        old_store = RecipeStore(self.service.root / 'universe_presets', 'universe_preset', lambda content: None)
        legacy = {key: copy.deepcopy(self.config[key]) for key in ('layout_count', 'preview', 'universe', 'size_sets')}
        identity = 'b' * 32
        revision = old_store.save(identity, 'Historical geometry', legacy)
        historical = old_store.path(identity, f'revisions/{revision}.json')
        historical.write_bytes(historical.read_bytes() + b'\n')
        before = {path.relative_to(self.service.root): path.read_bytes()
                  for folder in ('orb_presets', 'orb_collections', 'universe_presets')
                  for path in (self.service.root / folder).rglob('*') if path.is_file()}
        again = RecipeService(self.service.root, self.config)
        listing = again.bootstrap()['universes']
        self.assertNotIn(identity, [item['id'] for item in listing])
        self.assertIn(DEFAULT_UNIVERSE_ID, [item['id'] for item in listing])
        after = {path.relative_to(self.service.root): path.read_bytes()
                 for folder in ('orb_presets', 'orb_collections', 'universe_presets')
                 for path in (self.service.root / folder).rglob('*') if path.is_file()}
        self.assertEqual(before, after)

    def test_stale_generation_presets_are_excluded_and_cannot_load(self):
        store = RecipeStore(self.service.root / 'universe_presets', 'universe_preset', lambda content: None)
        settings = self.service.load_universe(DEFAULT_UNIVERSE_ID)['content']
        for index, version in enumerate(('universe-v1', 'universe-v2')):
            with self.subTest(version=version):
                identity = f'{index + 300:032x}'
                revision = store.save(identity, 'Stale settings', {**settings, 'generator_version': version})
                with self.assertRaisesRegex(ValueError, 'Unsupported'):
                    self.service.load_universe(identity, revision)
                listed_ids = {entry['id'] for entry in self.service.bootstrap()['universes']}
                self.assertNotIn(identity, listed_ids)
                self.assertIn(DEFAULT_UNIVERSE_ID, listed_ids)

    def test_default_is_never_overwritten(self):
        before = self.default_files()
        for kind, identity in (('collection', DEFAULT_COLLECTION_ID), ('universe', DEFAULT_UNIVERSE_ID)):
            loaded = getattr(self.service, 'load_' + kind)(identity)
            self.assertTrue(loaded['read_only'])
            for name in ('Default', 'Renamed default'):
                with self.subTest(kind=kind, name=name), self.assertRaises(ValueError):
                    getattr(self.service, 'save_' + kind)(name, loaded['content'], identity)
        again = RecipeService(self.folder.name, self.config)
        self.assertEqual(again.load_collection(DEFAULT_COLLECTION_ID), self.saved)
        self.assertEqual(before, self.default_files())
        bootstrap = again.bootstrap()
        self.assertTrue(bootstrap['collections'][0]['read_only'])
        self.assertTrue(bootstrap['universes'][0]['read_only'])

    def default_files(self):
        result = {}
        for directory, identity in (('orb_collections', DEFAULT_COLLECTION_ID), ('universe_presets', DEFAULT_UNIVERSE_ID)):
            root = Path(self.folder.name) / directory / identity
            for path in root.rglob('*'):
                if path.is_file():
                    result[f'{directory}/{path.relative_to(root).as_posix()}'] = path.read_bytes()
        return result

    def test_storage_blocks_default_mutation_before_writing_any_files(self):
        before = self.default_files()
        for store, identity in ((self.service.collections, DEFAULT_COLLECTION_ID),
                                (self.service.universes, DEFAULT_UNIVERSE_ID)):
            loaded = store.load(identity)
            revision = store.list_entries()[0]['current_revision']
            operations = (
                lambda: store.save(identity, 'Changed', loaded['content']),
                lambda: store.write(identity, 'preset.json', b'changed', immutable=False),
                lambda: store.write(identity, 'revisions/' + 'a' * 64 + '.json', b'changed'),
                lambda: store.copy_revision(identity, revision, identity, 'Changed'),
                lambda: store.merge_previews(identity, []),
            )
            for operation in operations:
                with self.assertRaises(ValueError):
                    operation()
                self.assertEqual(before, self.default_files())

    def test_default_name_is_reserved_for_both_libraries(self):
        before = self.default_files()
        for kind, identity, store in (('collection', DEFAULT_COLLECTION_ID, self.service.collections),
                                     ('universe', DEFAULT_UNIVERSE_ID, self.service.universes)):
            loaded = getattr(self.service, 'load_' + kind)(identity)
            editable = getattr(self.service, 'save_' + kind)('Custom', loaded['content'], identity, save_as=True)
            self.assertFalse(editable['read_only'])
            for name in ('Default', ' default ', 'DEFAULT'):
                for destination, save_as in ((None, False), (identity, True), (editable['id'], False)):
                    with self.subTest(kind=kind, name=name, destination=destination), self.assertRaises(ValueError):
                        getattr(self.service, 'save_' + kind)(name, loaded['content'], destination, save_as=save_as)
                with self.assertRaises(ValueError):
                    store.copy_revision(identity, loaded['revision'], 'e' * 32, name)
            renamed = getattr(self.service, 'save_' + kind)('Custom renamed', editable['content'], editable['id'])
            self.assertEqual(renamed['name'], 'Custom renamed')
        self.assertEqual(before, self.default_files())

    def test_revision_tampering_fails(self):
        path = self.service.collections.path(DEFAULT_COLLECTION_ID, 'revisions/' + self.saved['revision'] + '.json')
        path.write_bytes(path.read_bytes() + b' ')
        with self.assertRaisesRegex(ValueError, 'Altered revision'):
            self.service.load_collection(DEFAULT_COLLECTION_ID)

    def test_header_identity_and_name_limits(self):
        with self.assertRaisesRegex(ValueError, '1..120'):
            self.service.save_collection('x' * 121, self.saved['content'])
        store = self.service.collections
        path = store.path(DEFAULT_COLLECTION_ID, 'preset.json')
        header = json.loads(path.read_bytes())
        header['id'] = 'f' * 32
        path.write_text(json.dumps(header), encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'header'):
            store.load(DEFAULT_COLLECTION_ID, self.saved['revision'])

    def test_revision_listing_and_portable_store_copy(self):
        store = self.service.collections
        editable = self.service.save_collection('Editable', self.saved['content'], DEFAULT_COLLECTION_ID, save_as=True)
        later = self.service.save_collection('Renamed', self.saved['content'], editable['id'])
        listing = next(item for item in store.list_entries() if item['id'] == editable['id'])
        self.assertEqual(listing['revisions'], sorted([editable['revision'], later['revision']]))
        destination = 'e' * 32
        revision = store.copy_revision(DEFAULT_COLLECTION_ID, self.saved['revision'], destination, 'Copy')
        self.assertEqual(store.load(destination, revision)['content'], self.saved['content'])
        self.assertEqual(store.path(destination, 'attribution/LICENSE.PixelPlanets').read_bytes(),
                         store.path(DEFAULT_COLLECTION_ID, 'attribution/LICENSE.PixelPlanets').read_bytes())
        self.assertEqual(store.preview_manifest(destination), store.preview_manifest(DEFAULT_COLLECTION_ID))

    def test_saved_previews_match_selected_recipe_revision(self):
        self.assertEqual(len(self.saved['previews']), 6)
        editable = self.service.save_collection('Editable', self.saved['content'], DEFAULT_COLLECTION_ID, save_as=True)
        content = copy.deepcopy(self.saved['content'])
        content['orb_presets'][0]['construction']['dither'] = True
        changed = self.service.save_collection('Changed construction', content, editable['id'])
        self.assertEqual(len(changed['previews']), 3)
        self.assertEqual(len(self.service.load_collection(editable['id'], editable['revision'])['previews']), 6)
        copied = self.service.save_collection('Copy with previews', self.saved['content'], DEFAULT_COLLECTION_ID, save_as=True)
        self.assertEqual(len(copied['previews']), 6)
        self.assertTrue(all(copied['id'] in item['thumbnail_url'] for item in copied['previews']))

    def test_missing_or_corrupt_optional_previews_do_not_invalidate_recipes(self):
        sample = self.saved['previews'][0]
        self.service.collections.path(DEFAULT_COLLECTION_ID, 'previews/' + sample['file']).write_bytes(b'corrupt')
        loaded = self.service.load_collection(DEFAULT_COLLECTION_ID)
        self.assertTrue(loaded['readiness']['ready'])
        self.assertEqual(loaded['previews'], [])
        self.assertIn('Altered', loaded['preview_error'])

    def test_rgba_alpha_and_hidden_layers_survive_round_trip(self):
        content = copy.deepcopy(self.saved['content'])
        orb = content['orb_presets'][0]
        color = content['colors'][orb['tuples'][0]['color_preset_id']]
        color['rgba'][0] = color['rgba'][0][:7] + '42'
        for layer in orb['construction']['layers']:
            orb['construction']['layers'][layer] = False
        saved = self.service.save_collection('Alpha', content)
        loaded = self.service.load_collection(saved['id'], saved['revision'])
        self.assertEqual(loaded, saved)
        palette = loaded['content']['colors'][loaded['content']['orb_presets'][0]['tuples'][0]['color_preset_id']]
        self.assertTrue(palette['rgba'][0].endswith('42'))


if __name__ == '__main__':
    unittest.main()
