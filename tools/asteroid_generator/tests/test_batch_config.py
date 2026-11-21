import sys
from pathlib import Path
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from batch_config import DEFAULTS, atlas_layout, resolve_seeds, validate_config


class BatchConfigTests(unittest.TestCase):
    def test_default_atlas_contains_every_rotation_frame(self):
        config = validate_config({})
        layout = atlas_layout(config)
        self.assertEqual(config, DEFAULTS)
        self.assertEqual(layout, {
            "columns": 12, "rows": 12, "width": 768, "height": 768, "frame_count": 136,
        })

    def test_partial_settings_merge_without_mutating_defaults(self):
        config = validate_config({"variants": "plain", "frame_count": 3, "atlas_columns": 2})
        self.assertEqual(atlas_layout(config)["rows"], 2)
        self.assertEqual(DEFAULTS["variants"], "all")

    def test_invalid_settings_fail_before_rendering(self):
        invalid = [
            [], None, {"unknown": 1}, {"asteroid_count": True}, {"asteroid_count": 1.0},
            {"frame_count": 0}, {"resolution": 66}, {"style_seed": -1},
            {"shape_seed": 2**31}, {"spin_seed": "23456"}, {"variants": []},
            {"template": "custom.py"}, {"rotation": "x"}, {"atlas_columns": 129},
            {"prop_scale_min": float("nan")}, {"prop_scale_max": float("inf")},
            {"prop_scale_min": True}, {"prop_count_min": 20, "prop_count_max": 10},
            {"prop_scale_min": 2, "prop_scale_max": 1},
        ]
        for payload in invalid:
            with self.subTest(payload=payload), self.assertRaises(ValueError):
                validate_config(payload)

    def test_render_and_atlas_budgets(self):
        for payload in (
            {"asteroid_count": 16, "frame_count": 64},
            {"frame_count": 64, "resolution": 256},
            {"atlas_columns": 1, "resolution": 128},
        ):
            with self.subTest(payload=payload), self.assertRaises(ValueError):
                validate_config(payload)

    def test_fixed_batch_seeds_are_reproducible_with_distinct_shapes(self):
        config = validate_config({"asteroid_count": 5})
        effective, seeds = resolve_seeds(config)
        self.assertEqual((effective, seeds), resolve_seeds(config))
        self.assertEqual(seeds["shape"][0], 23456)
        self.assertEqual(len(set(seeds["shape"])), 5)
        self.assertEqual(seeds["style"], [12346] * 5)
        self.assertEqual(seeds["spin"], [34567] * 5)
        _, extended = resolve_seeds({**config, "asteroid_count": 6})
        self.assertEqual(seeds["shape"], extended["shape"][:5])

    def test_blank_seeds_resolve_once_and_can_be_replayed(self):
        config = validate_config({"style_seed": None, "shape_seed": None, "spin_seed": None})
        with patch("batch_config.secrets.randbelow", side_effect=[12, 34, 56]):
            effective, seeds = resolve_seeds(config)
        self.assertEqual(seeds, {"style": [12], "shape": [34], "spin": [56]})
        self.assertIsNone(config["style_seed"])
        self.assertEqual((effective, seeds), resolve_seeds(effective))


if __name__ == "__main__":
    unittest.main()
