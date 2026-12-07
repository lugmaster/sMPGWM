import sys
from pathlib import Path
import unittest

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from custom_material_palette import preserve_material_colors, trim_material_mask


class CustomMaterialPaletteTests(unittest.TestCase):
    def test_attachment_palette_is_shared_and_rock_outline_alpha_are_unchanged(self):
        frames = []
        masks = []
        for offset in (0, 40):
            data = np.zeros((8, 8, 4), dtype=np.uint8)
            data[1:7, 1:7] = (120, 110, 100, 255)
            for index in range(16):
                data[2 + index // 4, 2 + index % 4] = (100 + offset + index * 3, 10 + index, 30, 255)
            mask = np.zeros((8, 8), dtype=np.uint8)
            mask[2:6, 2:6] = 255
            mask[0, 0] = 255
            frames.append(Image.fromarray(data))
            masks.append(Image.fromarray(mask))

        def rock_palette(frame, return_rgba):
            data = np.array(frame)
            data[..., :3] = (44, 55, 66)
            return Image.fromarray(data)

        results = preserve_material_colors(frames, masks, rock_palette)
        colors = set()
        for frame, mask, result in zip(frames, masks, results):
            source = np.asarray(frame)
            actual = np.asarray(result)
            selected = (np.asarray(mask) > 0) & (source[..., 3] > 127)
            self.assertTrue(np.array_equal(actual[..., 3], source[..., 3]))
            self.assertTrue(np.all(actual[..., :3][~selected] == (44, 55, 66)))
            colors.update(tuple(color) for color in actual[..., :3][selected])
        self.assertGreater(len(colors), 1)
        self.assertLessEqual(len(colors), 8)

    def test_fully_occluded_custom_material_uses_only_rock_palette(self):
        frame = Image.new('RGBA', (4, 4), (90, 80, 70, 255))
        mask = Image.new('L', frame.size, 0)
        result = preserve_material_colors([frame], [mask], lambda image, rgba: Image.new('RGBA', image.size, (1, 2, 3, 255)))
        self.assertEqual(result[0].getpixel((2, 2)), (1, 2, 3, 255))

    def test_trimmed_pixels_cannot_recolor_outline_layers(self):
        frame = Image.new('RGBA', (5, 5), (100, 20, 30, 255))
        mask = Image.new('L', frame.size, 255)
        result = np.asarray(trim_material_mask(frame, mask, 1))
        self.assertEqual(np.count_nonzero(result), 9)
        self.assertTrue(np.all(result[0] == 0))
        self.assertTrue(np.all(result[-1] == 0))
        self.assertTrue(np.all(result[:, 0] == 0))
        self.assertTrue(np.all(result[:, -1] == 0))


if __name__ == '__main__':
    unittest.main()
