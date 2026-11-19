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

    def test_grid_integer_division_and_row_wrap(self):
        icons = self.parse_fixture("IconsTwo", """
var icons = new IconDefinition[3];
for (var index = 0; index < icons.Length; index++)
    icons[index] = atlasProvider.CreateIcon(0, index % 2 * 60 + 2, index / 2 * 60 + 2, 56, 56);
return icons;""", "\n".join(
            f"public static IconDefinition Icon{i} => IconDefinitions.GetIconTwo({i});" for i in range(3)
        ))
        self.assertEqual([icon["rect"] for icon in icons], [[2, 2, 56, 56], [62, 2, 56, 56], [2, 62, 56, 56]])

    def test_out_of_bounds_rejected(self):
        with self.assertRaisesRegex(ValueError, "Out-of-bounds"):
            self.parse_fixture("IconsOne", "return [atlasProvider.CreateIcon(0, 120, 1, 16, 16)];",
                               "public static IconDefinition Star => IconDefinitions.GetIcon(0);")

    def test_missing_reference_rejected(self):
        with self.assertRaisesRegex(ValueError, "Incomplete"):
            self.parse_fixture("IconsOne", "return [atlasProvider.CreateIcon(0, 1, 1, 16, 16)];", "")

    def test_duplicate_index_rejected(self):
        with self.assertRaisesRegex(ValueError, "Duplicate or invalid"):
            self.parse_fixture("IconsOne", "return [atlasProvider.CreateIcon(0, 1, 1, 16, 16)];", """
public static IconDefinition Star => IconDefinitions.GetIcon(0);
public static IconDefinition Moon => IconDefinitions.GetIcon(0);""")

    def test_invalid_index_rejected(self):
        with self.assertRaisesRegex(ValueError, "Duplicate or invalid"):
            self.parse_fixture("IconsOne", "return [atlasProvider.CreateIcon(0, 1, 1, 16, 16)];",
                               "public static IconDefinition Star => IconDefinitions.GetIcon(1);")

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
