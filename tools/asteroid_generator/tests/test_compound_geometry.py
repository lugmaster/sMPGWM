import math
from pathlib import Path
import sys
import unittest

from PIL import Image, ImageChops, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from compound_geometry import compose_frames


class CompoundGeometryTests(unittest.TestCase):
    def sequences(self, count=3, size=(32, 32)):
        result = []
        for component in range(count):
            sequence = []
            for frame in range(2):
                image = Image.new('RGBA', size)
                inset = 3 + frame
                ImageDraw.Draw(image).ellipse(
                    (inset, inset, size[0] - inset - 1, size[1] - inset - 1),
                    fill=((230, 40, 50), (20, 210, 70), (30, 60, 240))[component] + (255,))
                sequence.append(image)
            result.append(sequence)
        return result

    def placed_alpha(self, image, offset, size):
        alpha = Image.new('L', size)
        alpha.paste(image.getchannel('A').point(lambda value: 255 if value >= 128 else 0), tuple(offset))
        return alpha

    def test_each_shape_overlaps_every_frame_and_uses_only_requested_cells(self):
        shapes = {
            'horizontal': (2, (64, 32), None),
            'vertical': (2, (32, 64), None),
            'top_left': (3, (64, 64), (1, 1)),
            'top_right': (3, (64, 64), (0, 1)),
            'bottom_left': (3, (64, 64), (1, 0)),
            'bottom_right': (3, (64, 64), (0, 0)),
        }
        for shape, (count, size, missing) in shapes.items():
            with self.subTest(shape=shape):
                source = self.sequences(count)
                before = [[frame.tobytes() for frame in sequence] for sequence in source]
                frames, offsets = compose_frames(source, shape)
                self.assertEqual(len(offsets), count)
                self.assertEqual(len(frames), 2)
                self.assertEqual([[frame.tobytes() for frame in sequence] for sequence in source], before)
                for frame_index, image in enumerate(frames):
                    self.assertEqual(image.size, size)
                    masks = [self.placed_alpha(sequence[frame_index], offset, size)
                             for sequence, offset in zip(source, offsets)]
                    for mask in masks[1:]:
                        overlap = ImageChops.multiply(masks[0], mask).histogram()[255]
                        required = math.ceil(min(masks[0].histogram()[255], mask.histogram()[255]) * 0.12)
                        self.assertGreaterEqual(overlap, required)
                    if missing:
                        x, y = missing
                        self.assertIsNone(image.getchannel('A').crop((x * 32, y * 32, (x + 1) * 32,
                                                                    (y + 1) * 32)).getbbox())

    def test_seam_softening_changes_colors_without_changing_outer_alpha(self):
        sources = self.sequences(2)
        sharp, sharp_offsets = compose_frames(sources, 'horizontal', seam_blur=0)
        softened, soft_offsets = compose_frames(sources, 'horizontal', seam_blur=2)
        self.assertEqual(sharp_offsets, soft_offsets)
        for frame_index, (before, after) in enumerate(zip(sharp, softened)):
            self.assertEqual(before.getchannel('A').tobytes(), after.getchannel('A').tobytes())
            self.assertTrue(ImageChops.difference(before, after).convert('RGB').getbbox())
            expected = Image.new('RGBA', before.size)
            for source, offset in zip(sources, sharp_offsets):
                expected.alpha_composite(source[frame_index], tuple(offset))
            self.assertEqual(before.getchannel('A').tobytes(), expected.getchannel('A').tobytes())
            self.assertEqual(after.getpixel((7, 16)), before.getpixel((7, 16)))

    def test_rectangular_cells_are_not_resized(self):
        sources = self.sequences(2, (64, 128))
        frames, offsets = compose_frames(sources, 'vertical', seam_blur=0)
        self.assertEqual(frames[0].size, (64, 256))
        expected = Image.new('RGBA', (64, 256))
        for source, offset in zip(sources, offsets):
            expected.alpha_composite(source[0], tuple(offset))
        self.assertEqual(frames[0].tobytes(), expected.tobytes())

    def test_underfilled_rectangle_sources_align_without_clipping_or_filling_missing_cell(self):
        for width, height in ((128, 64), (64, 128)):
            sources = []
            for index in range(3):
                image = Image.new('RGBA', (width, height))
                ImageDraw.Draw(image).ellipse((width // 2 - 10, height // 2 - 12,
                                              width // 2 + 10, height // 2 + 12),
                                             fill=(80 + index * 70, 70, 140, 255))
                sources.append([image])
            for shape in ('horizontal', 'vertical', 'top_left', 'top_right', 'bottom_left', 'bottom_right'):
                with self.subTest(size=(width, height), shape=shape):
                    count = 2 if shape in ('horizontal', 'vertical') else 3
                    frames, offsets = compose_frames(sources[:count], shape, seam_blur=0)
                    result = frames[0]
                    expected = Image.new('RGBA', result.size)
                    occupied = 0
                    placed = []
                    for source, offset in zip(sources, offsets):
                        expected.alpha_composite(source[0], tuple(offset))
                        mask = self.placed_alpha(source[0], offset, result.size)
                        original_pixels = source[0].getchannel('A').histogram()[255]
                        self.assertEqual(mask.histogram()[255], original_pixels)
                        placed.append(mask)
                    self.assertEqual(result.tobytes(), expected.tobytes())
                    for mask in placed[1:]:
                        self.assertGreaterEqual(ImageChops.multiply(placed[0], mask).histogram()[255],
                                                math.ceil(min(placed[0].histogram()[255],
                                                              mask.histogram()[255]) * 0.12))
                    for y in range(0, result.height, height):
                        for x in range(0, result.width, width):
                            occupied += result.getchannel('A').crop((x, y, x + width, y + height)).getbbox() is not None
                    self.assertEqual(occupied, count)

    def test_invalid_shapes_counts_empty_frames_and_parameters_are_rejected(self):
        for shape, count in (('unknown', 2), ('horizontal', 3), ('top_left', 2)):
            with self.subTest(shape=shape, count=count), self.assertRaises(ValueError):
                compose_frames(self.sequences(count), shape)
        for values in ({'seam_blur': -1}, {'seam_blur': float('nan')},
                       {'overlap': 0}, {'overlap': 0.6}, {'overlap': float('inf')}):
            with self.subTest(values=values), self.assertRaises(ValueError):
                compose_frames(self.sequences(2), 'horizontal', **values)
        source = self.sequences(2)
        source[1][0] = Image.new('RGBA', (32, 32))
        with self.assertRaises(ValueError):
            compose_frames(source, 'horizontal')
        source = self.sequences(2)
        source[1].pop()
        with self.assertRaises(ValueError):
            compose_frames(source, 'horizontal')


if __name__ == '__main__':
    unittest.main()
