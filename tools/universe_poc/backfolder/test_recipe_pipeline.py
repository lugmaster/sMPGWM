import copy
import json
import os
from datetime import datetime, timezone
from pathlib import Path
import tempfile
import subprocess
import sys
import threading
import unittest
from unittest.mock import patch

from PIL import Image

from collection_renderer import capture
from layout import iter_bodies
from orb_model import SELECTION_POLICY, TUPLE_SELECTION_POLICY
from preset_store import digest, encode
from recipe_generate import generate_recipe_batch, generate_recipe_universe
from recipe_renderer import prepare_source, resolve_recipe, source_identity, ensure_sources_available, local_path
from recipe_service import RecipeService, DEFAULT_COLLECTION_ID, DEFAULT_UNIVERSE_ID
from universe_settings import GENERATOR_VERSION

ROOT = Path(__file__).parent
TEST_UNIVERSE_ID = 'a' * 32


class RecipePipelineTests(unittest.TestCase):
    def fixture(self, root):
        config = json.loads((ROOT / 'config.json').read_bytes())
        config['source_project'] = 'missing-upstream'
        config['godot_executable'] = 'missing-godot'
        (root / 'config.json').write_bytes(encode(config))
        service = RecipeService(root, config)
        universe = service.load_universe(DEFAULT_UNIVERSE_ID)
        universe['content'].update(universe_size='small', planets='few', moons='many', small_systems='few')
        revision = service.universes.save(TEST_UNIVERSE_ID, 'Test world', universe['content'])
        collection = service.load_collection(DEFAULT_COLLECTION_ID)
        return config, service, collection, revision

    @staticmethod
    def fake_map(layout, requests, root, config, destination, target_width=None):
        with Image.new('RGB', (64, 36), '#102030') as image:
            image.save(destination)

    @staticmethod
    def fake_source(root, defaults, orb, color, seed, frame, cancel):
        identity, definition = source_identity(orb, color, seed, frame, defaults)
        folder = root / 'fake-sources' / identity
        folder.mkdir(parents=True, exist_ok=True)
        source = folder / 'image.png'
        with Image.new('RGBA', (16, 16), (frame * 20, seed % 255, 100, 255)) as image:
            image.save(source)
        (folder / 'LICENSE.PixelPlanets').write_text('Fixture license')
        return source, {'id': identity, 'definition': definition, 'sha256': digest(source.read_bytes())}, False

    def test_selected_sources_portable_outputs_and_warm_export(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            _, _, collection, revision = self.fixture(root)
            with patch('recipe_generate.ensure_sources_available'), patch('recipe_generate.prepare_source', side_effect=self.fake_source) as renderer, patch('recipe_generate.render_map', side_effect=self.fake_map):
                result = generate_recipe_universe(root, DEFAULT_COLLECTION_ID, collection['revision'], TEST_UNIVERSE_ID, revision, 21)
                completed_at = datetime.fromisoformat(result['manifest']['completed_at'])
                self.assertEqual(completed_at.utcoffset(), timezone.utc.utcoffset(completed_at))
                self.assertNotIn('completed_at', result['manifest']['inputs'])
                export = root / result['export_relative_path']
                layout = json.loads((export / 'layouts/layout_01/layout.json').read_bytes())
                sources = set()
                semantic = set()
                for system in layout['systems']:
                    for body in iter_bodies(system):
                        sources.add(body['source_id'])
                        semantic.add(body['orb_preset_id'])
                        self.assertEqual(body['phase'], body['frame_index'] / 9)
                        self.assertTrue((export / 'assets' / (body['source_id'] + '-source.png')).is_file())
                        self.assertTrue((export / 'assets' / (body['asset_id'] + '.png')).is_file())
                self.assertEqual(renderer.call_count, len(sources))
                self.assertEqual(len(semantic), 2)
                self.assertLessEqual(len(sources), 6)
                renderer.reset_mock()
                warm = generate_recipe_universe(root, DEFAULT_COLLECTION_ID, collection['revision'], TEST_UNIVERSE_ID, revision, 21)
                renderer.assert_not_called()
                self.assertEqual(warm, result)
                (export / 'overview.png').write_bytes(b'corruption')
                with self.assertRaisesRegex(ValueError, 'Altered completed export'):
                    generate_recipe_universe(root, DEFAULT_COLLECTION_ID, collection['revision'], TEST_UNIVERSE_ID, revision, 21)

    def test_cancelled_preparation_never_publishes_export(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            _, _, collection, revision = self.fixture(root)
            with patch('recipe_generate.ensure_sources_available'), patch('recipe_generate.prepare_source', side_effect=InterruptedError('cancelled')):
                with self.assertRaises(InterruptedError):
                    generate_recipe_universe(root, DEFAULT_COLLECTION_ID, collection['revision'], TEST_UNIVERSE_ID, revision, 22)
            self.assertEqual(list((root / 'exports').iterdir()), [])

    def test_batch_outputs_reproduce_standalone_in_fresh_process_and_empty_cache(self):
        with tempfile.TemporaryDirectory() as first, tempfile.TemporaryDirectory() as second:
            batch_root, standalone_root = Path(first), Path(second)
            _, _, collection, revision = self.fixture(batch_root)
            _, _, other_collection, other_revision = self.fixture(standalone_root)
            self.assertEqual(collection['revision'], other_collection['revision'])
            self.assertEqual(revision, other_revision)
            local_config = json.loads((standalone_root / 'config.json').read_bytes())
            local_config['universe']['width_world'] = 123
            local_config['size_sets']['small']['sun_diameter_world'] = 1
            local_config['seed'] = 999
            (standalone_root / 'config.json').write_bytes(encode(local_config))
            with patch('recipe_generate.ensure_sources_available'), patch('recipe_generate.prepare_source', side_effect=self.fake_source), patch('recipe_generate.render_map', side_effect=self.fake_map), patch('recipe_generate.texture_pixels', return_value=32):
                batch = generate_recipe_batch(batch_root, DEFAULT_COLLECTION_ID, collection['revision'], TEST_UNIVERSE_ID, revision, 21, output_count=2)
                expanded = generate_recipe_batch(batch_root, DEFAULT_COLLECTION_ID, collection['revision'], TEST_UNIVERSE_ID, revision, 21, output_count=3)
            self.assertEqual(batch['outputs'], expanded['outputs'][:2])
            self.assertEqual([item['manifest']['seed'] for item in batch['outputs']], [21, 22])
            self.assertTrue(all(item['manifest']['generation_rules'] == GENERATOR_VERSION for item in batch['outputs']))
            self.assertTrue(all(item['manifest']['layout_count'] == 1 for item in expanded['outputs']))
            child = '''
import json, sys
from pathlib import Path
from unittest.mock import patch
from test_recipe_pipeline import RecipePipelineTests, TEST_UNIVERSE_ID
from recipe_service import DEFAULT_COLLECTION_ID
from recipe_generate import generate_recipe_universe
root, collection_revision, universe_revision = sys.argv[1:]
with patch('recipe_generate.ensure_sources_available'), patch('recipe_generate.prepare_source', side_effect=RecipePipelineTests.fake_source), patch('recipe_generate.render_map', side_effect=RecipePipelineTests.fake_map), patch('recipe_generate.texture_pixels', return_value=32):
    result = generate_recipe_universe(Path(root), DEFAULT_COLLECTION_ID, collection_revision, TEST_UNIVERSE_ID, universe_revision, 22)
print(json.dumps(result))
'''
            standalone = json.loads(subprocess.check_output(
                [sys.executable, '-c', child, str(standalone_root), collection['revision'], revision],
                cwd=ROOT, env={**os.environ, 'PYTHONHASHSEED': '713'}, text=True, timeout=120))
            second_output = batch['outputs'][1]
            self.assertEqual(second_output['manifest']['inputs'], standalone['manifest']['inputs'])
            self.assertEqual(second_output['manifest']['outputs'], standalone['manifest']['outputs'])
            self.assertEqual(second_output['manifest']['universe_sha256'], standalone['manifest']['universe_sha256'])
            self.assertEqual(second_output['export_relative_path'], standalone['export_relative_path'])
            relative = Path(second_output['export_relative_path']) / 'layouts/layout_01/layout.json'
            self.assertEqual((batch_root / relative).read_bytes(), (standalone_root / relative).read_bytes())
            universe_relative = Path(second_output['export_relative_path']) / 'universe.json'
            universe_bytes = (batch_root / universe_relative).read_bytes()
            self.assertEqual(universe_bytes, (standalone_root / universe_relative).read_bytes())
            self.assertEqual(digest(universe_bytes), standalone['manifest']['universe_sha256'])

    def test_invalid_batch_count_and_seed_range_fail_before_any_generation(self):
        for seed, count in ((0, 0), (0, 21), (0, True), (0, 1.5), (-1, 1),
                            (True, 1), (2**53, 1), (2**53 - 1, 2)):
            with self.subTest(seed=seed, count=count), patch('recipe_generate.generate_recipe_universe') as generate:
                with self.assertRaises(ValueError):
                    generate_recipe_batch(ROOT, 'unused', None, 'unused', None, seed, output_count=count)
                generate.assert_not_called()

    def test_batch_pins_revisions_once_even_if_library_headers_change(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            _, service, original, revision = self.fixture(root)
            collection = service.save_collection('Batch collection', original['content'])
            calls = []

            def generate(root, collection_id, collection_revision, universe_id, universe_revision,
                         seed, progress=None, cancel=None):
                calls.append((collection_revision, universe_revision, seed))
                content = service.load_universe(TEST_UNIVERSE_ID)['content']
                content['placement'] = 'isolated'
                service.save_universe('Changed while batching', content, TEST_UNIVERSE_ID)
                service.collections.save(collection['id'], 'Renamed while batching', collection['content'])
                return {'export_relative_path': f'exports/{seed}', 'manifest': {'seed': seed}}

            with patch('recipe_generate.generate_recipe_universe', side_effect=generate):
                generate_recipe_batch(root, collection['id'], None, TEST_UNIVERSE_ID, None, 10, output_count=2)
            self.assertEqual(calls, [(collection['revision'], revision, 10), (collection['revision'], revision, 11)])

    def test_generation_exhausts_system_and_moon_pools_and_records_policy(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            _, service, original, revision = self.fixture(root)
            members = {'orb_presets': [], 'colors': {}}
            for index in range(2):
                orb = copy.deepcopy(original['content']['orb_presets'][1])
                orb['orb_preset_id'] = f'{index + 100:032x}'
                orb['body_roles'] = ['suns', 'planets', 'moons']
                orb['tuples'] = orb['tuples'][:1] if index == 0 else orb['tuples']
                saved_orb = service.save_orb(f'Pool member {index}', {
                    'orb_presets': [orb], 'colors': original['content']['colors']})
                members = service.add_collection_member(members, saved_orb['id'], saved_orb['revision'])
            collection = service.save_collection('Exhaustion collection', members)
            identities = {orb['orb_preset_id'] for orb in collection['content']['orb_presets']}

            def assert_cycles(bodies):
                selected = [body['orb_preset_id'] for body in bodies]
                for start in range(0, len(selected), 2):
                    cycle = selected[start:start + 2]
                    self.assertEqual(len(set(cycle)), len(cycle))
                    self.assertTrue(set(cycle).issubset(identities))

            with patch('recipe_generate.ensure_sources_available'), patch('recipe_generate.prepare_source', side_effect=self.fake_source), patch('recipe_generate.render_map', side_effect=self.fake_map):
                first = generate_recipe_universe(root, collection['id'], collection['revision'], TEST_UNIVERSE_ID, revision, 21)
                export = root / first['export_relative_path']
                inputs = json.loads((export / 'inputs.json').read_bytes())
                self.assertEqual(inputs['selection_policy'], SELECTION_POLICY)
                self.assertEqual(first['manifest']['selection_policy'], SELECTION_POLICY)
                self.assertEqual(inputs['tuple_selection_policy'], TUPLE_SELECTION_POLICY)
                self.assertEqual(first['manifest']['tuple_selection_policy'], TUPLE_SELECTION_POLICY)
                layout = json.loads((export / 'layouts/layout_01/layout.json').read_bytes())
                moon_groups = 0
                for system in layout['systems']:
                    planets = sorted(system['planets'], key=lambda body: body['id'])
                    assert_cycles([system['sun'], *planets])
                    for planet in planets:
                        assert_cycles(sorted(planet['moons'], key=lambda body: body['id']))
                        moon_groups += len(planet['moons']) >= 2
                self.assertGreater(moon_groups, 0)

                expanded = generate_recipe_batch(root, collection['id'], collection['revision'], TEST_UNIVERSE_ID, revision, 21, output_count=2)
                expanded_layout = json.loads((root / expanded['outputs'][0]['export_relative_path'] / 'layouts/layout_01/layout.json').read_bytes())
                self.assertEqual(expanded_layout, layout)
                for output in expanded['outputs']:
                    tuple_sequences = {identity: [] for identity in identities}
                    generated = json.loads((root / output['export_relative_path'] / 'layouts/layout_01/layout.json').read_bytes())
                    for system in sorted(generated['systems'], key=lambda item: item['id']):
                        bodies = [system['sun']]
                        for planet in sorted(system['planets'], key=lambda item: item['id']):
                            bodies.append(planet)
                            bodies.extend(sorted(planet['moons'], key=lambda item: item['id']))
                        for body in bodies:
                            tuple_sequences[body['orb_preset_id']].append((body['frame_index'], body['color_preset_id']))
                    for orb in collection['content']['orb_presets']:
                        sequence = tuple_sequences[orb['orb_preset_id']]
                        count = len(orb['tuples'])
                        self.assertGreater(len(sequence), count)
                        for start in range(0, len(sequence), count):
                            cycle = sequence[start:start + count]
                            self.assertEqual(len(set(cycle)), len(cycle))

    def test_generation_uses_authored_roles_instead_of_scene_role_masks(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            _, service, collection, revision = self.fixture(root)
            content = copy.deepcopy(collection['content'])
            orb = next(orb for orb in content['orb_presets'] if orb['scene_type'] == 'terran_dry')
            orb['body_roles'] = ['suns', 'planets', 'moons']
            orb['tuples'] = orb['tuples'][:1]
            content['orb_presets'] = [orb]
            saved = service.save_collection('One scene all roles', content)
            with patch('recipe_generate.ensure_sources_available'), patch('recipe_generate.prepare_source', side_effect=self.fake_source), patch('recipe_generate.render_map', side_effect=self.fake_map):
                result = generate_recipe_universe(root, saved['id'], saved['revision'], TEST_UNIVERSE_ID, revision, 21)
            layout = json.loads((root / result['export_relative_path'] / 'layouts/layout_01/layout.json').read_bytes())
            observed = set()
            for system in layout['systems']:
                for body in iter_bodies(system):
                    self.assertEqual(body['type'], 'terran_dry')
                    self.assertEqual(body['orb_preset_id'], orb['orb_preset_id'])
                    self.assertEqual(body['orb_library_revision'], saved['content']['member_pins'][0]['revision'])
                    self.assertEqual(body['orb_preset_revision'], saved['content']['orb_presets'][0]['revision'])
                    observed.add(body['kind'])
            self.assertEqual(observed, {'sun', 'planet', 'moon'})

    def test_preview_and_runtime_resolution_share_surface(self):
        with tempfile.TemporaryDirectory() as temporary:
            config, _, collection, _ = self.fixture(Path(temporary))
            orb = collection['content']['orb_presets'][0]
            color = collection['content']['colors'][orb['tuples'][0]['color_preset_id']]
            renamed = copy.deepcopy(orb)
            renamed['name'] = 'A renamed sun'
            self.assertEqual(resolve_recipe(orb, color, 3), resolve_recipe(renamed, color, 3))
            self.assertEqual(source_identity(orb, color, 3, 0, config), source_identity(renamed, color, 3, 0, config))
            self.assertNotEqual(resolve_recipe(orb, color, 3)['seed'], resolve_recipe(orb, color, 4)['seed'])

    def test_verified_source_cache_works_without_renderer(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            defaults, _, collection, _ = self.fixture(root)
            orb = collection['content']['orb_presets'][0]
            color = collection['content']['colors'][orb['tuples'][0]['color_preset_id']]
            identity, definition = source_identity(orb, color, 1, 0, defaults)
            cache = root / 'cache/orb_sources' / identity
            cache.mkdir(parents=True)
            with Image.new('RGBA', (4096, 4096), (20, 30, 40, 255)) as image:
                image.save(cache / 'image.png')
            (cache / 'LICENSE.PixelPlanets').write_text('Fixture license')
            (cache / 'manifest.json').write_bytes(encode({'id': identity, 'definition': definition,
                'license_sha256': digest((cache / 'LICENSE.PixelPlanets').read_bytes()), 'sha256': digest((cache / 'image.png').read_bytes())}))
            with patch('recipe_renderer.prepare', side_effect=ValueError('missing renderer')) as renderer:
                source, _, hit = prepare_source(root, defaults, orb, color, 1, 0, threading.Event())
                self.assertTrue(hit)
                renderer.assert_not_called()
                source.write_bytes(b'broken')
                with self.assertRaisesRegex(ValueError, 'missing renderer'):
                    prepare_source(root, defaults, orb, color, 1, 0, threading.Event())

    def test_invalid_requested_frames_fail_before_gpu_work(self):
        for indices in ([], [0, 0], [-1], [9], [True]):
            with self.assertRaises(ValueError):
                capture(None, None, None, None, None, None, frame_indices=indices)

    def test_missing_dependencies_rejected_before_any_capture(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            defaults, _, collection, _ = self.fixture(root)
            orb = collection['content']['orb_presets'][0]
            color = collection['content']['colors'][orb['tuples'][0]['color_preset_id']]
            provenance = {**orb['provenance'], 'engine_version': 'incompatible-engine'}
            with patch('recipe_renderer.prepare', return_value=(provenance, root, root)), patch('recipe_renderer.capture') as renderer:
                with self.assertRaisesRegex(ValueError, 'engine_version'):
                    ensure_sources_available(root, defaults, [(orb, color, 0)], 1, threading.Event())
                renderer.assert_not_called()

    def test_generated_paths_cannot_escape_root(self):
        with tempfile.TemporaryDirectory() as temporary:
            with self.assertRaises(ValueError):
                local_path(Path(temporary), '../outside')


if __name__ == '__main__':
    unittest.main()

