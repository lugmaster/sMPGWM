import ast
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from appearance_settings import APPEARANCE_PRESETS, appearance_overrides
from batch_config import DEFAULTS, resolve_seeds, validate_config
import batch_runner


class AppearanceSettingsTests(unittest.TestCase):
    def test_selected_presets_resolve_and_replay_their_defaults(self):
        expected_outlines = {
            'pixel-art-dusty-space': ['#000000', '#ffffff'],
            'pixel-art-2bit-demichrome-32x': ['#323c5a'],
            'pixel-art-steam-lords-32x': [],
            'pixel-art-sweetie-16-32x': ['#000000'],
        }
        for template in APPEARANCE_PRESETS:
            with self.subTest(template=template):
                config, seeds = resolve_seeds({'template': template})
                settings = config['appearance_settings']
                self.assertEqual(settings['alpha_clip'], 127)
                self.assertIsNone(settings['median_filter_size'])
                if template == 'realistic':
                    self.assertTrue(settings['use_antialiasing'])
                    self.assertNotIn('outline_colors', settings)
                    self.assertNotIn('preserve_custom_colors', settings)
                else:
                    self.assertEqual(settings['outline_colors'], expected_outlines[template])
                    self.assertTrue(settings['use_palette'])
                    self.assertTrue(settings['preserve_custom_colors'])
                    self.assertEqual(settings['trim_pixel_edges'], 1)
                self.assertEqual(resolve_seeds(config), (config, seeds))

    def test_partial_overrides_do_not_share_mutable_defaults(self):
        config = validate_config({'template': 'pixel-art-dusty-space',
                                  'appearance_settings': {'use_palette': False}})
        self.assertEqual(config['appearance_settings']['outline_colors'], ['#000000', '#ffffff'])
        config['appearance_settings']['outline_colors'].clear()
        self.assertEqual(APPEARANCE_PRESETS['pixel-art-dusty-space']['outline_colors'], ['#000000', '#ffffff'])
        original = validate_config({})
        original['appearance_settings']['alpha_clip'] = None
        self.assertEqual(DEFAULTS['appearance_settings']['alpha_clip'], 127)
        payload = {'template': 'pixel-art-dusty-space', 'appearance_settings': {'outline_colors': ['#ABCDEF']}}
        config = validate_config(payload)
        self.assertEqual(config['appearance_settings']['outline_colors'], ['#abcdef'])
        config['appearance_settings']['outline_colors'].clear()
        self.assertEqual(payload['appearance_settings']['outline_colors'], ['#ABCDEF'])

    def test_invalid_or_unavailable_settings_fail_before_rendering(self):
        invalid = [None, [], {'unknown': 1}, {'use_antialiasing': True},
                   {'alpha_clip': True}, {'alpha_clip': 255}, {'alpha_clip': -1},
                   {'alpha_clip': 127.0}, {'median_filter_size': 2}, {'median_filter_size': 3.0},
                   {'median_filter_size': True}, {'use_palette': 1}, {'preserve_custom_colors': 1},
                   {'preserve_custom_colors': None}, {'preserve_custom_colors': 'true'}, {'trim_pixel_edges': True},
                   {'trim_pixel_edges': -1}, {'trim_pixel_edges': 5}, {'outline_colors': None},
                   {'outline_colors': '#ffffff'}, {'outline_colors': ['white']},
                   {'outline_colors': ['#ffffffff']}, {'outline_colors': [123]},
                   {'outline_colors': ['#ffffff'] * 5}]
        for settings in invalid:
            with self.subTest(settings=settings), self.assertRaises(ValueError):
                validate_config({'template': 'pixel-art-dusty-space', 'appearance_settings': settings})
        for settings in ({'use_antialiasing': 1}, {'outline_colors': []}, {'use_palette': False},
                         {'preserve_custom_colors': True}, {'trim_pixel_edges': 0}):
            with self.subTest(settings=settings), self.assertRaises(ValueError):
                validate_config({'appearance_settings': settings})

    def test_runner_forwards_explicit_render_controls(self):
        config, seeds = resolve_seeds({
            'template': 'pixel-art-dusty-space',
            'appearance_settings': {'outline_colors': ['#123456'], 'trim_pixel_edges': 0,
                                    'alpha_clip': None, 'median_filter_size': 5, 'use_palette': False},
        })
        with tempfile.TemporaryDirectory() as directory:
            request_path = Path(directory) / 'request.json'
            request_path.write_text(json.dumps({'config': config, 'seeds': seeds}), encoding='utf-8')
            with patch.object(sys, 'argv', ['batch_runner.py', '--', str(request_path)]), patch.object(batch_runner.runpy, 'run_path') as run:
                batch_runner.main()
        overrides = run.call_args.kwargs['init_globals']['_BATCH_CONFIG']
        for key, value in {'PIXEL_OUTLINE_COLORS': [(18, 52, 86, 255)],
                           'TRIM_PIXEL_EDGES': None, 'ALPHA_CLIP': None,
                           'MEDIAN_FILTER_SIZE': 5, 'PALETTE_NAME': None,
                           'USE_ANTIALIASING': False, 'PRESERVE_CUSTOM_COLORS': False,
                           'SCALE_TO_FIT': True}.items():
            self.assertEqual(overrides[key], value, key)
        original = appearance_overrides('realistic', {'use_antialiasing': False})
        self.assertFalse(original['USE_ANTIALIASING'])
        for template in APPEARANCE_PRESETS:
            if template != 'realistic':
                self.assertEqual(appearance_overrides(template, {})['PALETTE_NAME'], template.removeprefix('pixel-art-'))

    def test_custom_material_colors_require_palette_and_explicit_enabled_setting(self):
        for palette, preserve in ((False, False), (False, True), (True, False), (True, True)):
            with self.subTest(palette=palette, preserve=preserve):
                config, seeds = resolve_seeds({
                    'template': 'pixel-art-dusty-space',
                    'appearance_settings': {'use_palette': palette, 'preserve_custom_colors': preserve},
                })
                self.assertEqual(resolve_seeds(config), (config, seeds))
                self.assertEqual(config['appearance_settings']['preserve_custom_colors'], preserve)
                overrides = appearance_overrides(config['template'], config['appearance_settings'])
                self.assertEqual(overrides['PRESERVE_CUSTOM_COLORS'], palette and preserve)
        self.assertFalse(appearance_overrides('realistic', {})['PRESERVE_CUSTOM_COLORS'])

    def test_runner_forwards_custom_material_color_preservation(self):
        for preserve in (False, True):
            with self.subTest(preserve=preserve):
                config, seeds = resolve_seeds({
                    'template': 'pixel-art-dusty-space',
                    'appearance_settings': {'preserve_custom_colors': preserve},
                })
                with tempfile.TemporaryDirectory() as directory:
                    request_path = Path(directory) / 'request.json'
                    request_path.write_text(json.dumps({'config': config, 'seeds': seeds}), encoding='utf-8')
                    with patch.object(sys, 'argv', ['batch_runner.py', '--', str(request_path)]), patch.object(batch_runner.runpy, 'run_path') as run:
                        batch_runner.main()
                overrides = run.call_args.kwargs['init_globals']['_BATCH_CONFIG']
                self.assertEqual(overrides['PRESERVE_CUSTOM_COLORS'], preserve)
                self.assertEqual(overrides['PALETTE_NAME'], 'dusty-space')

    def test_outline_settings_change_actual_sprite_postprocessing(self):
        import numpy as np
        from PIL import Image, ImageFilter

        tree = ast.parse((ROOT / 'asteroid_generator.py').read_text(encoding='utf-8'))
        postprocess = next(node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == 'postprocess_image')
        compiled = compile(ast.Module(body=[postprocess], type_ignores=[]), 'asteroid_generator.py', 'exec')
        source = Image.new('RGBA', (9, 9), (0, 0, 0, 0))
        source.putpixel((4, 4), (90, 100, 110, 255))
        for colors, expected in (([], 1), (['#000000'], 5), (['#000000', '#ffffff'], 13)):
            with self.subTest(colors=colors):
                namespace = {'np': np, 'Image': Image, 'ImageFilter': ImageFilter,
                             **appearance_overrides('pixel-art-dusty-space', {'outline_colors': colors, 'trim_pixel_edges': 0})}
                exec(compiled, namespace)
                result = namespace['postprocess_image'](source)
                self.assertEqual(np.count_nonzero(np.array(result)[..., 3]), expected)
                if len(colors) == 2:
                    self.assertEqual(result.getpixel((4, 2)), (255, 255, 255, 255))


if __name__ == '__main__':
    unittest.main()
