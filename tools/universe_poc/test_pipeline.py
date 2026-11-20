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
        self.assertEqual(len(requests), 234)
        self.assertEqual(sum(request["kind"] == "planet" for request in requests), 216)
        self.assertEqual(len({request["id"] for request in requests}), len(requests))
        groups = {}
        for request in requests:
            self.assertGreater(request["seed"], 0)
            self.assertLess(request["seed"], 1000)
            self.assertEqual(request["render_px"], round(request["diameter_world"] / 10))
            groups.setdefault((request["size_set"], request["type"]), []).append(request["seed"])
        for seeds in groups.values():
            self.assertEqual(len(seeds), len(set(seeds)))

    def test_sprite_inputs_repeat_and_do_not_depend_on_layout_count(self):
        original = make_requests(self.config)
        self.assertEqual(original, make_requests(self.config))
        self.config["layout_count"] += 1
        self.assertEqual(original, make_requests(self.config))
        self.config["seed"] += 1
        self.assertNotEqual(original, make_requests(self.config))

    def test_too_small_preview_body_is_rejected_before_rendering(self):
        self.config["size_sets"]["small"]["moon_diameter_world"] = 30
        with self.assertRaisesRegex(ValueError, "preview diameter"):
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
