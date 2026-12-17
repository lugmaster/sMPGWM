"""Run with: python -m unittest discover -s tools/asset_browser -p 'test_*.py'."""

from pathlib import Path
import struct
import tempfile
import unittest
from unittest.mock import patch

import build_catalog


class CatalogTests(unittest.TestCase):
    def parse_fixture(self, name, definitions, properties):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            (root / "atlas.png").write_bytes(
                b"\x89PNG\r\n\x1a\n" + struct.pack(">I", 13) + b"IHDR" + struct.pack(">II", 128, 128)
            )
            source = root / f"{name}.cs"
            source.write_text(
                f"public static class {name} {{\n"
                "internal static IconDefinition[] LoadDefinitions(out IconAtlasProvider atlasProvider) {\n"
                'atlasProvider = new IconAtlasProvider("res://atlas.png");\n'
                + definitions + "\n}\npublic static class Group {\n" + properties + "\n}\n}\n"
            )
            with patch.object(build_catalog, "GAME", root):
                return build_catalog.parse_icons(source)

    def test_explicit_regions_and_references(self):
        icons = self.parse_fixture("IconsOne", "return [atlasProvider.CreateIcon(0, 21, 1, 16, 16)];",
                                   "public static IconDefinition Star => IconDefinitions.GetIcon(0);")
        self.assertEqual(icons[0]["reference"], "IconsOne.Group.Star")
        self.assertEqual(icons[0]["rect"], [21, 1, 16, 16])

    def test_invalid_regions_and_references_are_rejected(self):
        star = "public static IconDefinition Star => IconDefinitions.GetIcon(0);"
        moon = "public static IconDefinition Moon => IconDefinitions.GetIcon(0);"
        for x, references, error in (
            (120, star, "Out-of-bounds"),
            (1, "", "Incomplete"),
            (1, star + "\n" + moon, "Duplicate or invalid"),
            (1, star.replace("(0)", "(1)"), "Duplicate or invalid"),
        ):
            with self.subTest(x=x, references=references), self.assertRaisesRegex(ValueError, error):
                self.parse_fixture("IconsOne", f"return [atlasProvider.CreateIcon(0, {x}, 1, 16, 16)];", references)

    def test_repository_grid_mapping(self):
        icons = build_catalog.parse_icons(build_catalog.UI / "IconsTwo.cs")
        self.assertEqual(icons[0]["reference"], "IconsTwo.Andymeneely.PoliceBadge")
        self.assertEqual(icons[0]["rect"], [2, 2, 56, 56])
        self.assertEqual(icons[64]["rect"], [3842, 2, 56, 56])
        self.assertEqual(icons[65]["rect"], [2, 62, 56, 56])
        self.assertEqual(icons[-1]["rect"], [1142, 3842, 56, 56])

    def test_unsupported_expression_is_not_executed(self):
        with self.assertRaisesRegex(ValueError, "Unsupported"):
            build_catalog.integer_expression("__import__('os')", 0)


if __name__ == "__main__":
    unittest.main()
