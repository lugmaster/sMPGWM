import json
from pathlib import Path
import tempfile
import unittest

from texture_renderer import _digest, _encode, texture_definition, texture_path


class TextureRendererTests(unittest.TestCase):
    def setUp(self):
        root = Path(__file__).resolve().parent
        folder = root / 'orb_collections/398829fe02475f66ba9c01b3a00d8c91'
        header = json.loads((folder / 'preset.json').read_bytes())
        collection = json.loads((folder / 'revisions' / (header['current_revision'] + '.json')).read_bytes())['content']
        self.orb = collection['orb_presets'][0]
        item = self.orb['tuples'][0]
        self.color = collection['colors'][item['color_preset_id']]
        self.body = {'tuple': item, 'surface_seed': 12345}
        self.metadata = {'upstream_fingerprint': self.orb['provenance']['upstream_fingerprint']}
        self.settings = {'rendering_method': 'gl_compatibility', 'rendering_driver': 'opengl3'}

    def definition(self):
        return texture_definition(self.orb, self.color, self.body, self.metadata, self.settings)

    def test_saved_recipe_controls_shader(self):
        definition = self.definition()
        recipe = definition['recipe']
        for field in ('scene', 'layers', 'palette_groups', 'dither', 'rotation_radians', 'light_origin'):
            self.assertEqual(recipe[field], self.orb['construction'][field])
        self.assertEqual(recipe['colors'], self.color['rgba'])
        self.assertEqual(recipe['seed'], self.body['surface_seed'])
        self.assertEqual(recipe['phase'], self.body['tuple']['frame_index'] / 9)
        self.assertEqual(definition['shader_pixels'], 4096)

    def test_variant_and_seed_change_cache_identity(self):
        original = _digest(_encode(self.definition()))
        self.body['surface_seed'] += 1
        self.assertNotEqual(original, _digest(_encode(self.definition())))
        self.body['surface_seed'] -= 1
        self.body['tuple'] = self.orb['tuples'][1]
        self.assertNotEqual(original, _digest(_encode(self.definition())))

    def test_unselected_variant_and_mismatched_source_rejected(self):
        self.body['tuple'] = {**self.body['tuple'], 'frame_index': 99}
        with self.assertRaises(ValueError):
            self.definition()
        self.body['tuple'] = self.orb['tuples'][0]
        self.metadata['upstream_fingerprint'] = '0' * 64
        with self.assertRaises(ValueError):
            self.definition()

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
