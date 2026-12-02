import json
from pathlib import Path
import tempfile
import threading
import time
import unittest
from unittest.mock import patch

import yaml
from definition_store import DefinitionStore

from preview_renderer import PreviewService
from rendering.capture import capture, digest, encoded
from rendering.canonical_star import source_files

ROOT = Path(__file__).parent


class PreviewServiceTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        (self.root / 'rendering.json').write_text('{}')
        self.celestial = DefinitionStore(ROOT).load('current_game')['celestials'][0]
        self.service = PreviewService(self.root)

    def tearDown(self):
        self.service.close()
        self.temporary.cleanup()

    def wait(self, identity):
        deadline = time.monotonic() + 5
        while time.monotonic() < deadline:
            state = self.service.status(identity)
            if state['status'] in ('complete', 'cancelled', 'failed'):
                return state
            time.sleep(0.01)
        self.fail('Preview did not finish')

    def test_completed_preview_exposes_only_its_generated_image(self):
        def capture(root, config, celestial, destination, cancel):
            self.assertEqual(celestial, self.celestial)
            (destination / 'preview.png').write_bytes(b'image')
        with patch('preview_renderer.capture', capture):
            job = self.service.start(self.celestial)
            result = self.wait(job['id'])
            self.assertEqual(result['status'], 'complete')
            self.assertEqual(result['image'], '/previews/' + job['id'] + '.png')
            self.assertEqual(self.service.asset(job['id']).read_bytes(), b'image')
        with self.assertRaises(FileNotFoundError):
            self.service.asset('../rendering.json')

    def test_cancel_stops_job_and_does_not_expose_an_image(self):
        entered = threading.Event()
        def capture(root, config, celestial, destination, cancel):
            entered.set()
            if not cancel.wait(5):
                raise TimeoutError('Cancellation not received')
            raise InterruptedError()
        with patch('preview_renderer.capture', capture):
            job = self.service.start(self.celestial)
            self.assertTrue(entered.wait(5))
            self.service.cancel(job['id'])
            self.assertEqual(self.wait(job['id'])['status'], 'cancelled')
            with self.assertRaises(FileNotFoundError):
                self.service.asset(job['id'])

    def test_renderer_failure_is_reported_without_mutating_the_catalogue(self):
        original = json.dumps(self.celestial, sort_keys=True)
        with patch('preview_renderer.capture', side_effect=RuntimeError('Renderer unavailable')):
            result = self.wait(self.service.start(self.celestial)['id'])
        self.assertEqual(result['status'], 'failed')
        self.assertEqual(result['error'], 'Renderer unavailable')
        self.assertEqual(json.dumps(self.celestial, sort_keys=True), original)

    def test_invalid_recipe_does_not_launch_a_renderer(self):
        self.celestial['colors'] = ['invalid']
        with patch('preview_renderer.capture') as capture:
            with self.assertRaises(ValueError):
                self.service.start(self.celestial)
            capture.assert_not_called()

    def test_closed_service_does_not_create_preview_directories(self):
        self.service.close()
        with self.assertRaises(RuntimeError):
            self.service.start(self.celestial)
        self.assertFalse((self.root / 'workspace').exists())

    def test_cancellation_keeps_a_valid_cached_image_and_does_not_start_godot(self):
        cancel = threading.Event()
        destination = self.root / 'preview'
        destination.mkdir()
        config = {'rendering_method': 'gl_compatibility', 'rendering_driver': 'opengl3'}
        recipe = {key: self.celestial[key] for key in ('layers', 'dither', 'palette_groups', 'colors')}
        recipe.update(id='preview', scene=self.celestial['scene'].replace(
            'res://assets/world/celestial/PixelPlanets/', 'res://', 1), render_px=4096,
            seed=1, phase=0, rotation_radians=0, light_origin=[1.0, 0.5])
        cache_key = digest(encoded(['renderer', recipe, 'gl_compatibility', 'opengl3']))
        cache = self.root / 'cache' / (cache_key + '.png')
        cache.parent.mkdir()
        cache.write_bytes(b'cached image')
        with patch('rendering.capture.prepare', return_value=(self.root, Path('godot'), 'renderer')), \
                patch('rendering.capture.Image.open') as image, patch('rendering.capture.subprocess.Popen') as launch:
            image.return_value.__enter__.return_value.verify.side_effect = cancel.set
            with self.assertRaises(InterruptedError):
                capture(self.root, config, self.celestial, destination, cancel)
            launch.assert_not_called()
        self.assertEqual(cache.read_bytes(), b'cached image')

    def test_staged_star_includes_its_own_game_base_script(self):
        (self.root / 'Planets').mkdir()
        (self.root / 'Planets/Planet.gd').write_text('external base')
        sources = dict(source_files(self.root))
        self.assertEqual(sources['Planets/Planet.gd'], b'external base')
        self.assertIn(b'res://Planets/Star/Planet.gd', sources['Planets/Star/Star.gd'])
        self.assertIn(b'var surface_rng', sources['Planets/Star/Planet.gd'])


if __name__ == '__main__':
    unittest.main()
