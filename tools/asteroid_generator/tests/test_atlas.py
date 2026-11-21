import json
from pathlib import Path
import sys
import tempfile
import unittest

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from atlas import assemble_atlas
from batch_config import validate_config
from material_presets import MaterialPresetStore


class AtlasTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.config = validate_config({
            "variants": "pair", "frame_count": 3, "resolution": 32, "atlas_columns": 4,
        })
        self.manifest_path = self.root / "render_manifest.json"
        self.output = self.root / "assembled"
        self.colors = [(100, 20, 30, 128), (1, 2, 3, 0), (0, 200, 30, 255),
                       (30, 80, 240, 170), (70, 60, 50, 255), (123, 45, 67, 20)]
        items = []
        for index, variant in enumerate(("with_props", "without_props")):
            sheet = Image.new("RGBA", (96, 32))
            for frame in range(3):
                sheet.paste(self.colors[index * 3 + frame], (frame * 32, 0, (frame + 1) * 32, 32))
            source = f"sheet_{index}.png"
            sheet.save(self.root / source)
            sheet.close()
            items.append({
                "asteroid_index": 0, "variant": variant, "style_seed": 1, "shape_seed": 2,
                "spin_seed": 3, "spritesheet": source,
            })
        self.manifest = {"schema_version": 1, "frame_size": 32, "frame_count": 3, "items": items}
        self.write_manifest()

    def write_manifest(self):
        self.manifest_path.write_text(json.dumps(self.manifest), encoding="utf-8")

    def test_groups_families_and_exports_custom_names(self):
        from material_presets import FAMILY_NAMES
        self.config['variants'] = 'all'
        store = MaterialPresetStore(self.root / 'presets')
        preset = store.get('default', 1)
        preset['id'] = 'a' * 32
        preset['read_only'] = False
        preset['name'] = 'Custom'
        preset['materials']['BlackCrystal']['name'] = 'PurpleGem'
        self.config['material_preset_id'] = preset['id']
        self.config['material_preset_revision'] = 1
        self.manifest['material_preset'] = preset
        template = self.manifest['items'][0]
        self.manifest['items'] = [dict(template, variant=name)
                                  for name in reversed(('plain', *FAMILY_NAMES))]
        self.write_manifest()
        assemble_atlas(self.manifest_path, self.output, self.config)
        frames = json.loads((self.output / 'atlas.json').read_text())['frames']
        self.assertEqual([frame['source_family'] for frame in frames[::3]],
                         ['plain', *FAMILY_NAMES])
        self.assertEqual(frames[27]['variant'], 'PurpleGem')

    def configure_material_sequences(self, materials, variants, mode='all'):
        store = MaterialPresetStore(self.root / 'presets')
        preset = store.save({'id': None, 'base_revision': 0, 'name': 'Variable entries',
                             'materials': materials})
        self.config.update(variants=mode, material_preset_id=preset['id'], material_preset_revision=1)
        self.manifest['material_preset'] = preset
        self.manifest['items'] = []
        colors = {}
        for index, variant in enumerate(variants):
            source = f'variable_{index}.png'
            with Image.new('RGBA', (96, 32)) as sheet:
                for frame in range(3):
                    color = (index * 20 + frame, 80, 170, 255)
                    colors[variant, frame] = color
                    sheet.paste(color, (frame * 32, 0, (frame + 1) * 32, 32))
                sheet.save(self.root / source)
            self.manifest['items'].append({
                'asteroid_index': 0, 'variant': variant, 'style_seed': 1,
                'shape_seed': 2, 'spin_seed': 3, 'spritesheet': source,
            })
        self.write_manifest()
        return colors

    def test_two_ores_three_crystals_pack_only_selected_entries_in_order(self):
        original = MaterialPresetStore(self.root / 'presets').get('default')['materials']
        names = ['Ore2', 'Ore7', 'BlackCrystal', 'BlueCrystal', 'RedCrystal']
        materials = {name: original[name] for name in names}
        materials['BlackCrystal']['name'] = 'PurpleGem'
        colors = self.configure_material_sequences(
            materials, ['RedCrystal', 'Ore7', 'BlackCrystal', 'plain', 'Ore2', 'BlueCrystal'])
        result = assemble_atlas(self.manifest_path, self.output, self.config)
        self.assertEqual(result['variant_count'], 6)
        self.assertEqual(result['frame_count'], 18)
        metadata = json.loads((self.output / 'atlas.json').read_text())
        frames = metadata['frames']
        self.assertEqual([frame['material_id'] for frame in frames[::3]], ['plain', *names])
        self.assertEqual(frames[9]['variant'], 'PurpleGem')
        with Image.open(self.output / 'atlas.png') as atlas:
            for frame in frames:
                self.assertEqual(atlas.getpixel((frame['x'] + 10, frame['y'] + 10)),
                                 colors[frame['material_id'], frame['frame_index']])
        self.manifest['items'][0]['variant'] = 'GreenCrystal'
        self.write_manifest()
        with self.assertRaises(ValueError):
            assemble_atlas(self.manifest_path, self.output, self.config)

    def test_added_entries_can_share_source_without_losing_identity(self):
        original = MaterialPresetStore(self.root / 'presets').get('default')['materials']
        materials = {
            'Ore10': dict(original['Ore1'], source_family='Ore1', name='Copper'),
            'Ore9': dict(original['Ore1'], source_family='Ore1', name='Iron'),
            'Crystal1': dict(original['BlackCrystal'], source_family='BlackCrystal', name='Gem'),
        }
        self.configure_material_sequences(materials, ['Crystal1', 'Ore10', 'plain', 'Ore9'])
        assemble_atlas(self.manifest_path, self.output, self.config)
        frames = json.loads((self.output / 'atlas.json').read_text())['frames'][::3]
        self.assertEqual([frame['material_id'] for frame in frames], ['plain', 'Ore9', 'Ore10', 'Crystal1'])
        self.assertEqual([frame['source_family'] for frame in frames], ['plain', 'Ore1', 'Ore1', 'BlackCrystal'])
        self.assertEqual([frame['variant'] for frame in frames], ['plain', 'Iron', 'Copper', 'Gem'])

    def test_empty_preset_exports_plain_for_all_and_pair_modes(self):
        for mode in ('all', 'pair'):
            with self.subTest(mode=mode):
                if mode == 'all':
                    self.configure_material_sequences({}, ['plain'], mode)
                else:
                    self.config['variants'] = mode
                result = assemble_atlas(self.manifest_path, self.output, self.config)
                self.assertEqual(result['variant_count'], 1)
                self.assertEqual(result['frame_count'], 3)
                frames = json.loads((self.output / 'atlas.json').read_text())['frames']
                self.assertEqual([frame['variant'] for frame in frames], ['plain'] * 3)

    def test_packs_every_frame_with_exact_rgba_and_frame_coordinates(self):
        result = assemble_atlas(self.manifest_path, self.output, self.config)
        self.assertEqual(result, {
            "columns": 4, "rows": 2, "width": 128, "height": 64,
            "frame_count": 6, "frame_size": 32, "variant_count": 2,
        })
        metadata = json.loads((self.output / "atlas.json").read_text())
        self.assertEqual(metadata["settings"], self.config)
        self.assertEqual(len(metadata["frames"]), 6)
        with Image.open(self.output / "atlas.png") as image:
            self.assertEqual(image.mode, "RGBA")
            for index, frame in enumerate(metadata["frames"]):
                x, y = (index % 4) * 32, (index // 4) * 32
                self.assertEqual((frame["x"], frame["y"]), (x, y))
                self.assertEqual(frame["frame_index"], index % 3)
                self.assertEqual(frame["variant"], "with_props" if index < 3 else "without_props")
                self.assertEqual(image.getpixel((x + 10, y + 10)), self.colors[index])
            self.assertEqual(image.getpixel((100, 40)), (0, 0, 0, 0))

    def configure_rectangular_sheets(self, width, height):
        self.config['resolution'] = f'{width}x{height}'
        self.manifest.pop('frame_size', None)
        self.manifest.update(schema_version=2, frame_width=width, frame_height=height)
        for index, item in enumerate(self.manifest['items']):
            with Image.new('RGBA', (width * 3, height)) as sheet:
                for frame in range(3):
                    sheet.paste(self.colors[index * 3 + frame],
                                (frame * width, 0, (frame + 1) * width, height))
                    sheet.putpixel(((frame + 1) * width - 1, height - 1), (index, frame, 255, 255))
                sheet.save(self.root / item['spritesheet'])
        self.write_manifest()

    def test_rectangular_frames_pack_exact_pixels_in_both_orientations(self):
        for width, height in ((64, 128), (128, 64)):
            with self.subTest(width=width, height=height):
                self.configure_rectangular_sheets(width, height)
                result = assemble_atlas(self.manifest_path, self.output, self.config)
                self.assertEqual(result, {
                    'columns': 4, 'rows': 2, 'width': width * 4, 'height': height * 2,
                    'frame_count': 6, 'frame_width': width, 'frame_height': height, 'variant_count': 2,
                })
                metadata = json.loads((self.output / 'atlas.json').read_text())
                self.assertEqual(metadata['schema_version'], 2)
                self.assertNotIn('frame_size', metadata)
                self.assertEqual((metadata['frame_width'], metadata['frame_height']), (width, height))
                with Image.open(self.output / 'atlas.png') as image:
                    for index, frame in enumerate(metadata['frames']):
                        x, y = index % 4 * width, index // 4 * height
                        self.assertEqual((frame['x'], frame['y'], frame['width'], frame['height']),
                                         (x, y, width, height))
                        with Image.open(self.root / self.manifest['items'][index // 3]['spritesheet']) as sheet:
                            source = sheet.crop((index % 3 * width, 0, (index % 3 + 1) * width, height))
                            tile = image.crop((x, y, x + width, y + height))
                            self.assertEqual(tile.tobytes(), source.tobytes())
                    self.assertEqual(image.getpixel((width * 3, height)), (0, 0, 0, 0))

    def test_rectangular_manifest_requires_explicit_matching_dimensions(self):
        self.configure_rectangular_sheets(64, 128)
        original = dict(self.manifest)
        for changes in ({'schema_version': 1, 'frame_size': 64},
                        {'schema_version': True}, {'schema_version': 3},
                        {'frame_width': None}, {'frame_height': 64},
                        {'frame_width': 64.0}, {'frame_height': True}):
            with self.subTest(changes=changes):
                self.manifest = {**original, **changes}
                self.write_manifest()
                with self.assertRaises(ValueError):
                    assemble_atlas(self.manifest_path, self.output, self.config)
        self.manifest = original
        self.write_manifest()
        with Image.new('RGBA', (128 * 3, 64)) as transposed:
            transposed.save(self.root / 'sheet_0.png')
        with self.assertRaises(ValueError):
            assemble_atlas(self.manifest_path, self.output, self.config)

    def test_repeated_pack_is_identical(self):
        assemble_atlas(self.manifest_path, self.output, self.config)
        png = (self.output / "atlas.png").read_bytes()
        metadata = (self.output / "atlas.json").read_bytes()
        assemble_atlas(self.manifest_path, self.output, self.config)
        self.assertEqual((self.output / "atlas.png").read_bytes(), png)
        self.assertEqual((self.output / "atlas.json").read_bytes(), metadata)

    def test_atlas_owns_applied_preset_and_rejects_mismatch(self):
        store = MaterialPresetStore(self.root / 'presets')
        preset = store.save({'id': None, 'base_revision': 0, 'name': 'Applied',
                             'materials': store.get('default')['materials']})
        self.config.update(material_preset_id=preset['id'], material_preset_revision=1)
        self.manifest['material_preset'] = preset
        self.write_manifest()
        assemble_atlas(self.manifest_path, self.output, self.config)
        metadata = json.loads((self.output / 'atlas.json').read_text())
        self.assertEqual(metadata['material_preset'], preset)
        self.config['material_preset_revision'] = 2
        with self.assertRaises(ValueError):
            assemble_atlas(self.manifest_path, self.output, self.config)
        del self.manifest['material_preset']
        self.write_manifest()
        with self.assertRaises(ValueError):
            assemble_atlas(self.manifest_path, self.output, self.config)

    def test_rejects_path_traversal_and_absolute_sources(self):
        for source in ("../outside.png", "C:/outside.png", "/outside.png", "sub\\image.png"):
            self.manifest["items"][0]["spritesheet"] = source
            self.write_manifest()
            with self.subTest(source=source), self.assertRaises(ValueError):
                assemble_atlas(self.manifest_path, self.output, self.config)
        self.assertFalse(self.output.exists())

    def test_rejects_missing_duplicate_and_wrong_variants(self):
        original = json.loads(json.dumps(self.manifest))
        invalid_items = [
            original["items"][:1], [original["items"][0], original["items"][0]],
            [{**original["items"][0], "variant": "Ore1"}, original["items"][1]],
            [{**original["items"][0], "asteroid_index": True}, original["items"][1]],
            [{**original["items"][0], "shape_seed": 77}, original["items"][1]],
        ]
        for items in invalid_items:
            self.manifest["items"] = items
            self.write_manifest()
            with self.subTest(items=items), self.assertRaises(ValueError):
                assemble_atlas(self.manifest_path, self.output, self.config)

    def test_rejects_mismatched_manifest_and_image_sizes(self):
        self.manifest["frame_size"] = 64
        self.write_manifest()
        with self.assertRaises(ValueError):
            assemble_atlas(self.manifest_path, self.output, self.config)
        self.manifest["frame_size"] = 32
        self.write_manifest()
        with Image.new("RGBA", (32, 32)) as image:
            image.save(self.root / "sheet_0.png")
        with self.assertRaises(ValueError):
            assemble_atlas(self.manifest_path, self.output, self.config)
        self.assertFalse((self.output / "atlas.png").exists())
        self.assertFalse((self.output / "atlas.json").exists())
        self.assertEqual(list(self.output.glob(".atlas-*")), [])


if __name__ == "__main__":
    unittest.main()
