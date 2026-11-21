from copy import deepcopy
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from compound_atlas import SHAPE_CELLS, extract_compound_frame
from compound_packing import pack_compounds


def compound(identifier, shape):
    cells = deepcopy(SHAPE_CELLS[shape])
    return {'id': identifier, 'kind': 'triple' if len(cells) == 3 else 'double',
            'shape': shape, 'occupied_cells': cells, 'frame_count': 1}


class CompoundPackingTests(unittest.TestCase):
    def assert_valid_layout(self, result, compounds, cell_width, cell_height, frame_count=1):
        columns, rows, frames = result
        self.assertEqual(len(frames), len(compounds) * frame_count)
        self.assertLessEqual(columns * cell_width, 8192)
        self.assertLessEqual(rows * cell_height, 8192)
        self.assertLessEqual(columns * cell_width * rows * cell_height, 16_777_216)
        self.assertEqual([(frame['compound_id'], frame['frame_index']) for frame in frames],
                         [(item['id'], index) for item in compounds for index in range(frame_count)])
        by_id = {item['id']: item for item in compounds}
        used = set()
        for frame in frames:
            item = by_id[frame['compound_id']]
            rotation = frame['rotation_degrees']
            allowed = (0,) if item['kind'] == 'double' else (0, 90, 180, 270) if cell_width == cell_height else (0, 180)
            self.assertIn(rotation, allowed)
            local = {tuple(cell) for cell in frame['local_occupied_cells']}
            expected = {tuple(cell) for cell in item['occupied_cells']}
            for _ in range(rotation // 90):
                expected = {(1 - y, x) for x, y in expected}
            self.assertEqual(local, expected)
            cells = {tuple(cell) for cell in frame['occupied_cells']}
            self.assertEqual(cells, {(frame['x'] // cell_width + x,
                                     frame['y'] // cell_height + y) for x, y in local})
            self.assertFalse(cells & used)
            used.update(cells)
            self.assertEqual(frame['x'] % cell_width, 0)
            self.assertEqual(frame['y'] % cell_height, 0)
            self.assertGreaterEqual(frame['x'], 0)
            self.assertGreaterEqual(frame['y'], 0)
            self.assertLessEqual(frame['x'] + frame['width'], columns * cell_width)
            self.assertLessEqual(frame['y'] + frame['height'], rows * cell_height)

    def test_all_triplet_pairs_preserve_grid_and_have_no_cell_collisions(self):
        for cell_width, cell_height in ((32, 32), (64, 128), (128, 64)):
            for first in ('top_left', 'top_right', 'bottom_left', 'bottom_right'):
                for second in ('top_left', 'top_right', 'bottom_left', 'bottom_right'):
                    with self.subTest(cells=(cell_width, cell_height), shapes=(first, second)):
                        items = [compound(0, first), compound(1, second)]
                        result = pack_compounds(items, cell_width, cell_height, 1, 3)
                        self.assert_valid_layout(result, items, cell_width, cell_height)

    def test_rotated_triplets_share_a_six_cell_rectangle(self):
        items = [compound(0, 'top_left'), compound(1, 'top_left')]
        result = pack_compounds(items, 64, 64, 1, 3)
        self.assertEqual(result[:2], (3, 2))
        self.assertTrue(any(frame['rotation_degrees'] for frame in result[2]))
        self.assert_valid_layout(result, items, 64, 64)

    def test_packing_is_deterministic_and_does_not_mutate_construction(self):
        items = [compound(index, shape) for index, shape in enumerate(
            ('horizontal', 'top_left', 'vertical', 'bottom_right', 'top_right', 'horizontal'))]
        before = deepcopy(items)
        first = pack_compounds(items, 32, 32, 2, 0)
        second = pack_compounds(items, 32, 32, 2, 0)
        self.assertEqual(first, second)
        self.assertEqual(items, before)
        self.assert_valid_layout(first, items, 32, 32, frame_count=2)

    def test_cancellation_stops_planning(self):
        def cancel():
            raise InterruptedError('Cancelled')
        with self.assertRaises(InterruptedError):
            pack_compounds([compound(0, 'top_left')], 64, 64, 1, 0, cancel)

    def test_image_count_and_atlas_width_limits(self):
        with self.assertRaises(ValueError):
            pack_compounds([compound(0, 'top_left')] * 4097, 64, 64, 1, 0)
        with self.assertRaises(ValueError):
            pack_compounds([compound(0, 'top_left')], 64, 64, 1, 129)

    def test_pixel_budget_counts_actual_packing_area(self):
        items = [compound(0, 'top_left'), compound(1, 'top_left')]
        with patch('compound_packing.MAX_PIXELS', 6 * 64 * 64):
            self.assertEqual(pack_compounds(items, 64, 64, 1, 3)[:2], (3, 2))
        with patch('compound_packing.MAX_PIXELS', 6 * 64 * 64 - 1):
            with self.assertRaises(ValueError):
                pack_compounds(items, 64, 64, 1, 3)

    def test_legacy_frame_extracts_its_rectangle(self):
        with Image.new('RGBA', (16, 16), (50, 60, 70, 128)) as atlas:
            frame = {'x': 4, 'y': 2, 'width': 8, 'height': 12}
            with extract_compound_frame(atlas, frame, 4, 4, True) as extracted:
                self.assertEqual(extracted.size, (8, 12))
                self.assertEqual(extracted.tobytes(), atlas.crop((4, 2, 12, 14)).tobytes())

    def test_masked_extraction_restores_original_pixels_after_rotation(self):
        rotations = {90: Image.Transpose.ROTATE_270, 180: Image.Transpose.ROTATE_180,
                     270: Image.Transpose.ROTATE_90}
        for cell_width, cell_height in ((4, 4), (4, 8), (8, 4)):
            for degrees in ((0, 90, 180, 270) if cell_width == cell_height else (0, 180)):
                with self.subTest(cells=(cell_width, cell_height), rotation=degrees):
                    original = Image.new('RGBA', (cell_width * 2, cell_height * 2))
                    local = set(map(tuple, SHAPE_CELLS['top_left']))
                    for cx, cy in local:
                        for y in range(cell_height):
                            for x in range(cell_width):
                                original.putpixel((cx * cell_width + x, cy * cell_height + y),
                                                  (20 + x * 9, 30 + y * 7, 50 + cx * 60 + cy * 30, 180 + x))
                    packed = original.transpose(rotations[degrees]) if degrees else original.copy()
                    for _ in range(degrees // 90):
                        local = {(1 - y, x) for x, y in local}
                    for cx, cy in {(0, 0), (0, 1), (1, 0), (1, 1)} - local:
                        packed.paste((255, 0, 255, 255), (cx * cell_width, cy * cell_height,
                                                       (cx + 1) * cell_width, (cy + 1) * cell_height))
                    frame = {'x': 0, 'y': 0, 'width': packed.width, 'height': packed.height,
                             'rotation_degrees': degrees, 'local_occupied_cells': [list(cell) for cell in sorted(local)]}
                    extracted = extract_compound_frame(packed, frame, cell_width, cell_height,
                                                       restore_orientation=True)
                    self.assertEqual(extracted.size, original.size)
                    self.assertEqual(extracted.tobytes(), original.tobytes())


if __name__ == '__main__':
    unittest.main()
