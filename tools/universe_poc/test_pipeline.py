import json
from pathlib import Path
import unittest

from generate import make_requests, validate_config


class PipelineInputTests(unittest.TestCase):
    def setUp(self):
        self.config = json.loads((Path(__file__).parent / "config.json").read_text(encoding="utf-8"))

    def test_catalogue_counts_and_valid_unique_upstream_seeds(self):
        validate_config(self.config)
        requests = make_requests(self.config)
        self.assertEqual(len(requests), 1116)
        self.assertEqual(sum(request["kind"] == "planet" for request in requests), 756)
        self.assertEqual(len({request["id"] for request in requests}), len(requests))
        groups = {}
        for request in requests:
            self.assertGreater(request["seed"], 0)
            self.assertLess(request["seed"], 1000)
            self.assertEqual(request["render_px"], round(4096 * request["diameter_world"] / 10000))
            groups.setdefault((request["size_set"], request["kind"], request["type"], request["color_schema"]), []).append(request["seed"])
        for seeds in groups.values():
            self.assertEqual(len(seeds), len(set(seeds)))

    def test_each_size_contains_all_type_palette_pattern_combinations(self):
        requests = make_requests(self.config)
        planet_types = {"terran_wet", "terran_dry", "islands", "no_atmosphere", "gas_giant_2", "ice", "lava"}
        expected = {
            "sun": ({"gas_giant_1", "star"}, 3, 18),
            "moon": (planet_types | {"asteroid"}, 3, 72),
            "planet": (planet_types, 9, 189),
        }
        for size in ("ultra_large", "large", "medium", "small"):
            for kind, (types, patterns, total) in expected.items():
                with self.subTest(size=size, kind=kind):
                    entries = [r for r in requests if r["size_set"] == size and r["kind"] == kind]
                    self.assertEqual(len(entries), total)
                    self.assertEqual({r["type"] for r in entries}, types)
                    combinations = {(r["type"], r["color_schema"], r["variant"]) for r in entries}
                    self.assertEqual(combinations, {(t, schema, pattern) for t in types
                                                   for schema in range(3) for pattern in range(patterns)})
                    names = set()
                    for entry in entries:
                        name = f'{entry["type"]}_{entry["color_schema"] + 1}_{entry["variant"] + 1:02d}'
                        self.assertEqual(entry["sprite_name"], name)
                        names.add(name)
                    self.assertEqual(len(names), total)

    def test_layout_references_exist(self):
        from layout import generate_layout, iter_bodies
        catalogue = {r["id"]: r for r in make_requests(self.config)}
        layout = generate_layout(self.config, self.config["seed"])
        for system in layout["systems"]:
            for body in iter_bodies(system):
                self.assertIn(body["sprite_id"], catalogue)
                request = catalogue[body["sprite_id"]]
                for field in ("sprite_name", "type", "color_schema", "variant", "kind"):
                    self.assertEqual(body[field], request[field], (body["id"], field))

    def test_sprite_inputs_repeat_and_do_not_depend_on_layout_count(self):
        original = make_requests(self.config)
        self.assertEqual(original, make_requests(self.config))
        self.config["layout_count"] += 1
        self.assertEqual(original, make_requests(self.config))
        self.config["seed"] += 1
        self.assertNotEqual(original, make_requests(self.config))

    def test_largest_sun_is_4096_and_other_textures_scale_with_world_size(self):
        requests = make_requests(self.config)
        for request in requests:
            if request["kind"] == "sun" and request["size_set"] == "ultra_large":
                self.assertEqual(request["render_px"], 4096)
            else:
                self.assertLess(request["render_px"], 4096)
            if request["kind"] == "sun" and request["size_set"] == "large":
                self.assertEqual(request["render_px"], 2048)

    def test_preview_scale_does_not_change_sprite_texture_resolution(self):
        original = make_requests(self.config)
        self.config["preview"]["scale_divisor"] = 20
        self.assertEqual(original, make_requests(self.config))

    def test_too_small_texture_body_is_rejected_before_rendering(self):
        self.config["size_sets"]["small"]["moon_diameter_world"] = 1
        with self.assertRaisesRegex(ValueError, "texture diameter"):
            validate_config(self.config)

    def test_invalid_variant_count_is_rejected(self):
        self.config["generation"]["variants_per_preset"] = 1000
        with self.assertRaisesRegex(ValueError, "variants_per_preset"):
            validate_config(self.config)

    def test_float_diameters_are_rejected(self):
        self.config["size_sets"]["small"]["sun_diameter_world"] = 2000.5
        with self.assertRaisesRegex(ValueError, "sun_diameter_world"):
            validate_config(self.config)

    def test_non_widescreen_dimensions_are_rejected(self):
        self.config["universe"]["height_world"] = self.config["universe"]["width_world"]
        with self.assertRaisesRegex(ValueError, "16:9"):
            validate_config(self.config)

    def test_insufficient_title_clearance_is_rejected(self):
        self.config["universe"]["edge_margin_world"] = 0
        with self.assertRaisesRegex(ValueError, "edge_margin_world"):
            validate_config(self.config)


if __name__ == "__main__":
    unittest.main()
