import json
from pathlib import Path
import tempfile
import unittest

from PIL import Image

from compose import compose, _font, _wrap


class ComposeTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.folder = Path(self.temporary.name)
        with Image.new("RGBA", (16, 32), "#ff0000ff") as image:
            image.save(self.folder / "sample.png")

    def write_manifest(self, samples):
        path = self.folder / "manifest.json"
        path.write_text(json.dumps(samples), encoding="utf-8")
        return path

    def sample(self, section="Asteroids", name="Iron asteroid"):
        return {"Section": section, "Name": name, "Detail": "Appearance 1",
                "Source": "res://assets/asteroids/atlas.png", "File": "sample.png", "Colors": []}

    def test_all_sections_and_rows_extend_the_board(self):
        output = self.folder / "board.png"
        single = compose(self.write_manifest([self.sample()]), output, columns=2)
        samples = [self.sample(), self.sample(name="Coal asteroid"),
                   self.sample(name="Crystal asteroid"), self.sample("Celestial presets", "Ice world")]
        samples[-1]["Colors"] = ["#123456ff", "#abcdef88"]
        dimensions = compose(self.write_manifest(samples), output, columns=2)
        self.assertEqual(dimensions[0], single[0])
        self.assertGreater(dimensions[1], single[1] * 2)
        with Image.open(output) as board:
            self.assertEqual(board.size, dimensions)
            self.assertEqual(board.mode, "RGB")
            colors = {color for _, color in board.getcolors(board.width * board.height)}
            self.assertIn((255, 0, 0), colors)
            self.assertIn((18, 52, 86), colors)

    def test_long_names_are_wrapped_without_losing_characters(self):
        font = _font(18, True)
        name = "Extraordinary" * 20
        lines = _wrap(name, font, 240)
        self.assertEqual("".join(lines), name)
        self.assertTrue(all(font.getlength(line) <= 240 for line in lines))
        output = self.folder / "board.png"
        normal = compose(self.write_manifest([self.sample()]), output)
        expanded = compose(self.write_manifest([self.sample(name=name)]), output)
        self.assertGreater(expanded[1], normal[1])

    def test_missing_images_and_empty_exports_fail(self):
        with self.assertRaisesRegex(ValueError, "no samples"):
            compose(self.write_manifest([]), self.folder / "board.png")
        sample = self.sample()
        sample["File"] = "missing.png"
        with self.assertRaises(FileNotFoundError):
            compose(self.write_manifest([sample]), self.folder / "board.png")

    def test_paths_cannot_escape_export_directory(self):
        sample = self.sample()
        sample["File"] = "../outside.png"
        with self.assertRaisesRegex(ValueError, "inside"):
            compose(self.write_manifest([sample]), self.folder / "board.png")


if __name__ == "__main__":
    unittest.main()
