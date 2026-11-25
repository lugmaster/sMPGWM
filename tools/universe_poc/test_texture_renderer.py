import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from texture_renderer import _digest, _encode, _patch_shader_lighting, prepare_textures, texture_definition, texture_path


class TextureRendererTests(unittest.TestCase):
    def setUp(self):
        root = Path(__file__).resolve().parent
        folder = root / 'orb_collections/398829fe02475f66ba9c01b3a00d8c91'
        header = json.loads((folder / 'preset.json').read_bytes())
        collection = json.loads((folder / 'revisions' / (header['current_revision'] + '.json')).read_bytes())['content']
        self.orb = collection['orb_presets'][0]
        self.color = collection['colors'][self.orb['color_preset_id']]
        self.body = {'preset': self.orb['orb_preset_id'], 'color_preset_id': self.orb['color_preset_id'],
                     'surface_seed': 12345, 'rotation_radians': 0.75, 'light_origin': [0.9, 0.2], 'full_light': False,
                     'frame_index': 5}
        self.metadata = {'upstream_fingerprint': self.orb['provenance']['upstream_fingerprint']}
        self.settings = {'rendering_method': 'gl_compatibility', 'rendering_driver': 'opengl3'}

    def definition(self, frame=0):
        return texture_definition(self.orb, self.color, self.body, self.metadata, self.settings, frame)

    def test_saved_recipe_controls_shader(self):
        definition = self.definition()
        recipe = definition['recipe']
        for field in ('scene', 'layers', 'palette_groups', 'dither'):
            self.assertEqual(recipe[field], self.orb['construction'][field])
        self.assertEqual(recipe['colors'], self.color['rgba'])
        self.assertEqual(recipe['seed'], self.body['surface_seed'])
        self.assertEqual(recipe['phase'], 0)
        for field in ('rotation_radians', 'light_origin', 'full_light'):
            self.assertEqual(recipe[field], self.body[field])
        self.assertEqual(definition['shader_pixels'], 4096)

    def test_variant_and_seed_change_cache_identity(self):
        original = _digest(_encode(self.definition()))
        self.body['surface_seed'] += 1
        self.assertNotEqual(original, _digest(_encode(self.definition())))
        self.body['surface_seed'] -= 1
        self.assertNotEqual(original, _digest(_encode(self.definition(1))))
        self.body['light_origin'] = [0.1, 0.8]
        self.assertNotEqual(original, _digest(_encode(self.definition())))
        self.body['full_light'] = True
        self.assertTrue(self.definition()['recipe']['full_light'])

    def test_invalid_frame_color_and_mismatched_source_rejected(self):
        with self.assertRaises(ValueError):
            self.definition(9)
        self.body['color_preset_id'] = 'missing'
        with self.assertRaises(ValueError):
            self.definition()
        self.body['color_preset_id'] = self.orb['color_preset_id']
        self.metadata['upstream_fingerprint'] = '0' * 64
        with self.assertRaises(ValueError):
            self.definition()

    def test_nine_deterministic_frames_are_resolved_from_runtime_state(self):
        universe = {'collection': {'orb_presets': [self.orb],
                    'colors': {self.color['color_preset_id']: self.color}}, 'bodies': [self.body]}
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            with patch('texture_renderer._prepare', return_value=(self.settings, self.metadata, root, root)), \
                    patch('texture_renderer.texture_path', side_effect=lambda path, identity: path / (identity + '.png')):
                first = prepare_textures(root, universe)
                frames = list(self.body['textures'])
                self.assertEqual(len(frames), 9)
                self.assertEqual(len(set(frames)), 9)
                self.assertEqual(self.body['texture'], frames[5])
                self.assertEqual(first, prepare_textures(root, universe))
                self.assertEqual(frames, self.body['textures'])
                self.body['frame_index'] = 2
                prepare_textures(root, universe)
                self.assertEqual(self.body['texture'], frames[2])
                self.assertEqual(frames, self.body['textures'])
                self.body['rotation_radians'] += 1
                prepare_textures(root, universe)
                self.assertTrue(set(frames).isdisjoint(self.body['textures']))

    def test_full_light_patch_preserves_directional_lighting_for_other_bodies(self):
        source = ('shader_type canvas_item;\nuniform vec2 light_origin = vec2(0.5);\n'
                  'void fragment() { float d_light = distance(UV, light_origin); '
                  'float light_d = distance(UV * vec2(1.0, 0.5), light_origin) * 0.3; }')
        patched = _patch_shader_lighting(source)
        self.assertIn('uniform bool smpgwm_full_light = false;', patched)
        self.assertIn('d_light = smpgwm_full_light ? 0.0 : (distance(UV, light_origin));', patched)
        self.assertIn('light_d = smpgwm_full_light ? 0.0 : (distance(UV * vec2(1.0, 0.5), light_origin) * 0.3);', patched)
        emissive = 'shader_type canvas_item; void fragment() { COLOR = vec4(1.0); }'
        self.assertEqual(_patch_shader_lighting(emissive), emissive)

    def test_cache_content_and_identity_verified(self):
        definition = self.definition()
        identity = _digest(_encode(definition))
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary) / 'cache/planet_textures' / identity
            folder.mkdir(parents=True)
            image = folder / 'image.png'
            image.write_bytes(b'original cached bytes')
            license_data = b'license'
            (folder / 'LICENSE.PixelPlanets').write_bytes(license_data)
            manifest = {'definition': definition, 'sha256': _digest(image.read_bytes()),
                        'license_sha256': _digest(license_data)}
            (folder / 'manifest.json').write_bytes(_encode(manifest))
            self.assertEqual(texture_path(temporary, identity), image)
            image.write_bytes(b'altered image')
            with self.assertRaises(ValueError):
                texture_path(temporary, identity)
            with self.assertRaises(ValueError):
                texture_path(temporary, '../outside')


if __name__ == '__main__':
    unittest.main()
