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
