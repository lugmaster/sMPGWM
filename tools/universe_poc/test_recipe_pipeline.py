import copy
import json
from pathlib import Path
import tempfile
import threading
import unittest
from unittest.mock import patch

from PIL import Image

from collection_renderer import capture
from layout import iter_bodies
from preset_store import digest, encode
from recipe_generate import generate_recipe_universe
from recipe_renderer import prepare_source, resolve_recipe, source_identity, ensure_sources_available, local_path
from recipe_service import RecipeService, DEFAULT_COLLECTION_ID, DEFAULT_UNIVERSE_ID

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
        universe['content']['layout_count'] = 1
        universe['content']['preview']['scale_divisor'] = 50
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

