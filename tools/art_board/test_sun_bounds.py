import json
from pathlib import Path
import unittest
from PIL import Image


class SunBoundsTests(unittest.TestCase):
    def test_game_rendered_suns_fill_their_samples(self):
        board = Path(__file__).resolve().parents[2] / "artifacts/art_board"
        manifest = board / "art-board.json"
        if not manifest.exists():
            self.skipTest("Run tools/art_board/generate.py first")
        found = set()
        for sample in json.loads(manifest.read_text()):
            if sample["Name"] not in ("Sun 1", "Sun 2.1"):
                continue
            found.add(sample["Name"])
            with self.subTest(sun=sample["Name"]), Image.open(board / sample["File"]) as image:
                bounds = image.convert("RGBA").getchannel("A").getbbox()
                self.assertIsNotNone(bounds)
                self.assertLessEqual(bounds[0], 2)
                self.assertLessEqual(bounds[1], 2)
                self.assertGreaterEqual(bounds[2], image.width - 2)
                self.assertGreaterEqual(bounds[3], image.height - 2)
                self.assertEqual(len(sample["Colors"]), 4)
        self.assertEqual(found, {"Sun 1", "Sun 2.1"})
