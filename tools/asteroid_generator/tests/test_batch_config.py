import sys
from pathlib import Path
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from batch_config import DEFAULTS, atlas_layout, frame_dimensions, resolve_seeds, validate_config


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

    def test_rectangular_frame_dimensions_and_layout(self):
        for resolution, dimensions in (('64x128', (64, 128)), ('128x64', (128, 64))):
            with self.subTest(resolution=resolution):
                config = validate_config({'resolution': resolution, 'variants': 'plain',
                                          'frame_count': 3, 'atlas_columns': 2})
                self.assertEqual(frame_dimensions(config), dimensions)
                self.assertEqual(atlas_layout(config), {
                    'columns': 2, 'rows': 2, 'width': dimensions[0] * 2,
                    'height': dimensions[1] * 2, 'frame_count': 3,
                })
                effective, seeds = resolve_seeds(config)
                self.assertEqual(effective['resolution'], resolution)
                self.assertEqual(resolve_seeds(effective), (effective, seeds))

    def test_invalid_frame_size_types_and_unsupported_rectangles(self):
        for resolution in (True, 64.0, '64', '64x64', '32x64', '128x256',
                           '64X128', '64 x 128', None, [64, 128], {'width': 64}):
            with self.subTest(resolution=resolution), self.assertRaises(ValueError):
                validate_config({'resolution': resolution})

    def test_rectangular_budgets_use_both_dimensions(self):
        wide_row = {'variants': 'plain', 'asteroid_count': 2, 'frame_count': 64,
                    'atlas_columns': 128}
        self.assertEqual(atlas_layout(validate_config({**wide_row, 'resolution': '64x128'}))['width'], 8192)
        with self.assertRaises(ValueError):
            validate_config({**wide_row, 'resolution': '128x64'})
        tall_column = {**wide_row, 'atlas_columns': 1}
        self.assertEqual(atlas_layout(validate_config({**tall_column, 'resolution': '128x64'}))['height'], 8192)
        with self.assertRaises(ValueError):
            validate_config({**tall_column, 'resolution': '64x128'})
        for resolution in ('64x128', '128x64'):
            with self.subTest(resolution=resolution):
                config = validate_config({'variants': 'pair', 'asteroid_count': 16, 'frame_count': 64,
                                          'atlas_columns': 64, 'resolution': resolution})
                layout = atlas_layout(config)
                self.assertEqual(layout['width'] * layout['height'], 16_777_216)
                with self.assertRaises(ValueError):
                    validate_config({'asteroid_count': 4, 'frame_count': 32, 'resolution': resolution})

    def test_compounds_require_three_frames_and_validate_settings(self):
        for frames in (1, 2):
            with self.assertRaises(ValueError):
                validate_config({'frame_count': frames})
            self.assertFalse(validate_config({'frame_count': frames, 'generate_compounds': False})['generate_compounds'])
        for key, value in (('compound_overlap', float('nan')), ('compound_overlap', .51),
                           ('compound_seam_width', 0), ('compound_seam_blur', 9),
                           ('compound_seed', -1), ('generate_compounds', 1)):
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                validate_config({key: value})

    def test_fixed_batch_seeds_are_reproducible_with_distinct_shapes(self):
        config = validate_config({"asteroid_count": 5, "compound_seed": 77})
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
        with patch("batch_config.secrets.randbelow", side_effect=[78, 12, 34, 56]):
            effective, seeds = resolve_seeds(config)
        self.assertEqual(seeds, {"style": [12], "shape": [34], "spin": [56]})
        self.assertIsNone(config["style_seed"])
        self.assertEqual((effective, seeds), resolve_seeds(effective))


if __name__ == "__main__":
    unittest.main()
