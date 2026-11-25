import copy
import io
import json
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

from PIL import Image

from generate import (assign_appearances, derived_seed, generate_universe, preflight,
                      texture_pixels, validate_config)
from layout import generate_layout, iter_bodies
from preset_store import PresetStore, digest


class PipelineInputTests(unittest.TestCase):
    def setUp(self):
        self.config = json.loads((Path(__file__).parent / "config.json").read_text(encoding="utf-8"))

    def test_resolution_is_independent_of_export_scale(self):
        expected = [4096, 2048, 1434, 819]
        for index, size in enumerate(("ultra_large", "large", "medium", "small")):
            diameter = self.config["size_sets"][size]["sun_diameter_world"]
            self.assertEqual(texture_pixels(self.config, diameter), expected[index])
        self.config["preview"]["scale_divisor"] = 20
        self.assertEqual(texture_pixels(self.config, 10000), 4096)
        self.config["generation"]["max_texture_px"] = 2048
        with self.assertRaisesRegex(ValueError, "fixed at 4096"):
            validate_config(self.config)

    def test_invalid_dimensions_and_seed(self):
        for path, value, message in (("sun_diameter_world", 2000.5, "sun_diameter_world"),
                                     ("moon_diameter_world", 1, "texture diameter")):
            config = copy.deepcopy(self.config)
            config["size_sets"]["small"][path] = value
            with self.assertRaisesRegex(ValueError, message):
                validate_config(config)
        self.config["seed"] = True
        with self.assertRaisesRegex(ValueError, "seed"):
            validate_config(self.config)

    def test_non_widescreen_and_title_clearance(self):
        self.config["universe"]["height_world"] += 1
        with self.assertRaisesRegex(ValueError, "16:9"):
            validate_config(self.config)
        self.config["universe"]["height_world"] -= 1
        self.config["universe"]["edge_margin_world"] = 0
        with self.assertRaisesRegex(ValueError, "edge_margin_world"):
            validate_config(self.config)

    def fixture(self, root):
        self.config["layout_count"] = 1
        self.config["preview"]["scale_divisor"] = 100
        self.config["universe"]["edge_margin_world"] = 14000
        self.config["source_project"] = "missing-source-project"
        self.config["godot_executable"] = "missing-godot.exe"
        for settings in self.config["size_sets"].values():
            settings["planet_count"] = [0, 0]
            settings["moon_count"] = [0, 0]
        store = PresetStore(root / "presets")
        preset = "a" * 32
        entries, files = [], []
        for size, settings in self.config["size_sets"].items():
            pixels = texture_pixels(self.config, settings["sun_diameter_world"])
            for frame in (1, 2):
                identity = digest(f"{size}/{frame}".encode())
                image = Image.new("RGBA", (pixels, pixels), (240, 120 + frame * 30, 20, 255))
                stream = io.BytesIO()
                image.save(stream, format="PNG")
                image.close()
                relative = f"collections/suns/{size}/star/{identity}/sprite.png"
                reference = store.write(preset, relative, stream.getvalue())
                files.append(reference)
                entries.append({"asset_id": identity, "source_id": identity, "role": "suns",
                                "size_category": size, "type": "star", "display_name": f"star_amber_{frame:02d}",
                                "diameter_world": settings["sun_diameter_world"], "dimensions": [pixels, pixels],
                                "sprite": relative, "thumbnail": relative, "source": relative,
                                "recipe": {"frame_number": frame, "phase": (frame - 1) / 9},
                                "sha256": reference["sha256"]})
        revision = store.save(preset, "Test", self.config, entries, files)
        return store, preset, revision

    def test_required_pools_and_stale_derivatives(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            store, preset, revision = self.fixture(root)
            manifest = store.load(preset, revision)
            pools = preflight(manifest, root / "presets" / preset)
            self.assertEqual(len(pools), 4)
            manifest["settings"]["size_sets"]["small"]["planet_count"] = [0, 1]
            with self.assertRaisesRegex(ValueError, "planets/small"):
                preflight(manifest, root / "presets" / preset)
            manifest["settings"]["size_sets"]["small"]["planet_count"] = [0, 0]
            manifest["entries"][0]["dimensions"][0] += 1
            with self.assertRaisesRegex(ValueError, "Stale derivative"):
                preflight(manifest, root / "presets" / preset)

    def test_selection_order_and_geometry_independence(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            store, preset, revision = self.fixture(root)
            manifest = store.load(preset, revision)
            original = generate_layout(self.config, 123)
            pools = preflight(manifest, root / "presets" / preset)
            first = copy.deepcopy(original)
            assign_appearances(first, pools, 123)
            manifest["entries"].reverse()
            second = copy.deepcopy(original)
            assign_appearances(second, preflight(manifest, root / "presets" / preset), 123)
            self.assertEqual(first, second)
            third = copy.deepcopy(original)
            assign_appearances(third, pools, 456)
            self.assertNotEqual([s["sun"]["asset_id"] for s in first["systems"]],
                                [s["sun"]["asset_id"] for s in third["systems"]])
            self.assertEqual([(s["x"], s["y"]) for s in first["systems"]],
                             [(s["x"], s["y"]) for s in third["systems"]])

    def test_captured_light_orientation_points_toward_sun(self):
        entry = {"asset_id": "example", "display_name": "example", "type": "ice",
                 "source_id": "source", "sha256": "hash",
                 "recipe": {"frame_number": 1, "phase": 0, "light_origin": [0.5, 1.0]}}
        sun = {"id": "sun", "kind": "sun", "size_set": "small", "rotation_degrees": 15}
        moon = {"id": "moon", "kind": "moon", "size_set": "small", "rotation_degrees": 270}
        planet = {"id": "planet", "kind": "planet", "size_set": "small", "rotation_degrees": 90,
                  "moons": [moon]}
        layout = {"systems": [{"sun": sun, "planets": [planet]}]}
        pools = {(role, "small"): [entry] for role in ("suns", "planets", "moons")}
        assign_appearances(layout, pools, 123)
        self.assertEqual(sun["rotation_degrees"], 15)
        self.assertEqual(planet["rotation_degrees"], 0)
        self.assertEqual(moon["rotation_degrees"], 180)

    def test_export_without_godot_repeat_and_integrity(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            store, preset, revision = self.fixture(root)
            before = {p.relative_to(root): digest(p.read_bytes()) for p in (root / "presets").rglob("*") if p.is_file()}
            with patch("subprocess.Popen", side_effect=AssertionError("Universe must never launch Godot")):
                first = generate_universe(root, preset, revision, 123)
                second = generate_universe(root, preset, None, 123)
            self.assertEqual(first, second)
            after = {p.relative_to(root): digest(p.read_bytes()) for p in (root / "presets").rglob("*") if p.is_file()}
            self.assertEqual(before, after)
            path = root / first["export_relative_path"]
            layout = json.loads((path / "layouts/layout_01/layout.json").read_bytes())
            self.assertEqual(layout["seed"], derived_seed(123, "layout", 0))
            self.assertTrue(all("asset_id" in body for system in layout["systems"] for body in iter_bodies(system)))
            self.assertFalse(any("seconds" in key for key in first["manifest"]))
            with tempfile.TemporaryDirectory() as copied:
                copied_root = Path(copied)
                shutil.copytree(root / "presets", copied_root / "presets")
                rebuilt = generate_universe(copied_root, preset, revision, 123)
                self.assertEqual(first["manifest"], rebuilt["manifest"])
            manifest = store.load(preset, revision)
            manifest["settings"]["layout_count"] = 2
            expanded_revision = store.save(preset, "Expanded", manifest["settings"], manifest["entries"], manifest["files"])
            expanded = generate_universe(root, preset, expanded_revision, 123)
            for filename in ("layout.json", "map.png", "screen.png"):
                relative = f"layouts/layout_01/{filename}"
                self.assertEqual(first["manifest"]["outputs"][relative], expanded["manifest"]["outputs"][relative])
            (path / "overview.png").write_bytes(b"altered")
            with self.assertRaisesRegex(ValueError, "altered export"):
                generate_universe(root, preset, revision, 123)

    def test_failed_export_is_not_published(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            store, preset, revision = self.fixture(root)
            with patch("generate.render_map", side_effect=RuntimeError("injected map error")):
                with self.assertRaisesRegex(RuntimeError, "injected"):
                    generate_universe(root, preset, revision, 77)
            self.assertEqual(list((root / "exports").rglob("manifest.json")), [])
            self.assertEqual(list((root / "exports").rglob(".staging-*")), [])
            self.assertEqual(len(list((root / "diagnostics").rglob("timings.json"))), 1)


if __name__ == "__main__":
    unittest.main()
