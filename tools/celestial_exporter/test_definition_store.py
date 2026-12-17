from copy import deepcopy
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import yaml

from definition_store import DefinitionStore, validate_celestial, validate_definition, yaml_fields


def catalogue(name="Current Game", version="4.0"):
    return {"name": name, "version": version, "celestials": [{
        "id": "sun_two", "name": "Sun II", "game_type": "sun", "supports_space_station": False, "scene_type": "star",
        "scene": "res://assets/world/celestial/PixelPlanets/Planets/Star/Star.tscn",
        "dither": False, "source_resolution": 4096, "layers": {"Star": True},
        "palette_groups": [{"node": "Star", "uniform": "colors", "offset": 0, "count": 4}],
        "colors": ["#ffffffff", "#cbf2ffff", "#68a2ffff", "#4567ffff"],
        "roles": ["suns"], "sizes": ["large", "medium", "small"], "weight": 1,
    }]}


class DefinitionStoreTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name) / "tools" / "celestial_exporter"
        self.store = DefinitionStore(self.root)

    def save(self, document=None, key=None, save_as=False):
        return self.store.save({"key": key, "save_as": save_as, **(document or catalogue())})

    def test_save_reload_preserves_explicit_ids_and_versions(self):
        original = catalogue(version="4.10")
        saved = self.save(original)
        self.assertEqual(saved, self.store.load("current_game"))
        self.assertEqual(saved["celestials"][0]["id"], "sun_two")
        self.assertEqual(saved["celestials"][0]["name"], "Sun II")
        self.assertEqual(saved["version"], "4.10")
        self.assertEqual(self.store.list(), [{"key": "current_game", "name": "Current Game", "version": "4.10"}])
        self.assertEqual(yaml.safe_load((self.root / "definitions/current_game.yml").read_text()), yaml_fields(original))
        self.assertEqual(list((self.root / "definitions").iterdir()), [self.root / "definitions/current_game.yml"])

    def test_save_overwrites_without_revisions(self):
        self.save()
        changed = catalogue(version="4.3")
        changed["celestials"][0]["name"] = "Blue Sun"
        self.save(changed, "current_game")
        self.assertEqual(self.store.load("current_game")["celestials"][0]["name"], "Blue Sun")
        self.assertEqual(len(list((self.root / "definitions").iterdir())), 1)

    def test_rename_and_save_as_have_separate_semantics(self):
        self.save()
        self.save(catalogue("Evening Sky"), "current_game", save_as=True)
        self.assertEqual(len(self.store.list()), 2)
        self.save(catalogue("Morning Sky"), "evening_sky")
        self.assertFalse((self.root / "definitions/evening_sky.yml").exists())
        self.assertEqual({row["key"] for row in self.store.list()}, {"current_game", "morning_sky"})
        self.assertEqual(self.store.delete("morning_sky"), {"deleted": "morning_sky"})
        self.assertEqual(len(self.store.list()), 1)

    def test_collisions_do_not_overwrite_another_catalogue(self):
        saved = self.save()
        for request in [(None, False), ("current_game", True)]:
            with self.subTest(request=request), self.assertRaisesRegex(ValueError, "already exists"):
                self.save(catalogue(version="4.9"), *request)
        self.assertEqual(self.store.load("current_game"), saved)

    def test_export_contains_only_game_fields_and_overwrites_single_file(self):
        game = self.root.parents[1] / "sMPGWM.Game/assets/game_data/entities/worlds/celestial_definitions.yml"
        game.parent.mkdir(parents=True)
        game.write_text("designer deployed data")
        self.save()
        result = self.store.export("current_game")
        output = self.root / result["path"]
        self.assertEqual(yaml.safe_load(output.read_text()),
                         {"Version": "4.0", "SchemaVersion": "4.0", "Celestials": yaml_fields(catalogue()["celestials"])})
        self.assertEqual(result, {"path": "export/celestial_definitions.yml", "version": "4.0", "count": 1})
        self.save(catalogue("Other Catalogue", "4.10"))
        self.store.export("other_catalogue")
        exported = yaml.safe_load(output.read_text())
        self.assertEqual(exported["Version"], "4.10")
        self.assertEqual(exported["SchemaVersion"], "4.0")
        self.assertEqual(list(output.parent.iterdir()), [output])
        self.assertEqual(game.read_text(), "designer deployed data")

    def test_invalid_export_preserves_previous_output(self):
        self.save()
        self.store.export("current_game")
        output = self.root / "export/celestial_definitions.yml"
        previous = output.read_bytes()
        document = catalogue()
        document["celestials"].append(deepcopy(document["celestials"][0]))
        (self.root / "definitions/current_game.yml").write_text(yaml.safe_dump(yaml_fields(document)))
        with self.assertRaisesRegex(ValueError, "Duplicate celestial"):
            self.store.export("current_game")
        self.assertEqual(output.read_bytes(), previous)

    def test_station_eligibility_survives_save_reload_and_export(self):
        for enabled in (False, True):
            with self.subTest(enabled=enabled):
                document = catalogue()
                document["celestials"][0]["supports_space_station"] = enabled
                self.save(document, "current_game" if enabled else None)
                self.assertIs(self.store.load("current_game")["celestials"][0]["supports_space_station"], enabled)
                result = self.store.export("current_game")
                exported = yaml.safe_load((self.root / result["path"]).read_text())
                self.assertIs(exported["Celestials"][0]["SupportsSpaceStation"], enabled)

    def test_failed_replace_preserves_previous_export_and_cleans_temporary(self):
        self.save()
        self.store.export("current_game")
        output = self.root / "export/celestial_definitions.yml"
        previous = output.read_bytes()
        self.save(catalogue(version="4.8"), "current_game")
        with patch("definition_store.os.replace", side_effect=OSError("disk error")), self.assertRaises(OSError):
            self.store.export("current_game")
        self.assertEqual(output.read_bytes(), previous)
        self.assertEqual(list(output.parent.iterdir()), [output])

    def test_duplicate_yaml_fields_are_rejected(self):
        self.save()
        path = self.root / "definitions/current_game.yml"
        path.write_text(path.read_text() + "Version: 2\n")
        with self.assertRaisesRegex(ValueError, "Duplicate YAML field"):
            self.store.load("current_game")

    def test_keys_cannot_escape_definitions(self):
        self.save()
        for key in ("../current_game", "C:/outside", "current_game.yml", "a/b", "a\\b", "", None):
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.store.load(key)
        self.assertTrue((self.root / "definitions/current_game.yml").exists())

    def test_symlink_export_is_rejected(self):
        self.save()
        outside = self.root.parents[1] / "outside"
        outside.mkdir()
        try:
            (self.root / "export").symlink_to(outside, target_is_directory=True)
        except OSError:
            self.skipTest("Creating symbolic links is unavailable")
        with self.assertRaisesRegex(ValueError, "symbolic links"):
            self.store.export("current_game")
        self.assertEqual(list(outside.iterdir()), [])


class DefinitionValidationTests(unittest.TestCase):
    def test_station_eligibility_requires_an_explicit_boolean(self):
        for value in (None, "false", "true", 0, 1, [], {}):
            with self.subTest(value=value):
                document = catalogue()
                document["celestials"][0]["supports_space_station"] = value
                with self.assertRaisesRegex(ValueError, "SupportsSpaceStation must be a boolean"):
                    validate_definition(document)
        document = catalogue()
        del document["celestials"][0]["supports_space_station"]
        with self.assertRaisesRegex(ValueError, "missing fields"):
            validate_definition(document)

    def test_only_current_game_version_strings_are_valid(self):
        for version in ("4.0", "4.1", "4.10", "4.999"):
            validate_definition(catalogue(version=version))
        for version in (True, None, 4, 4.0, "3.8", "5.0", "4", "4.", "4.-1", "4.1.1", "4.1\n"):
            with self.subTest(version=str(version)[:20]), self.assertRaises(ValueError):
                validate_definition(catalogue(version=version))

    def test_obsolete_root_and_extra_metadata_are_rejected(self):
        document = catalogue()
        document["obsolete_celestials"] = document.pop("celestials")
        with self.assertRaises(ValueError):
            validate_definition(document)
        document = catalogue()
        document["revision"] = "obsolete"
        with self.assertRaises(ValueError):
            validate_definition(document)

    def test_malformed_celestial_fields_are_rejected(self):
        cases = {"game_type": "Upper Case", "id": "Upper Case", "scene": "res://../bad.tscn", "dither": 1,
                 "source_resolution": 9000, "layers": {"Star": "true"}, "colors": ["#fff"],
                 "roles": ["unknown"], "sizes": ["small", "small"], "weight": -1}
        for key, value in cases.items():
            document = catalogue()
            document["celestials"][0][key] = value
            with self.subTest(key=key), self.assertRaises(ValueError):
                validate_definition(document)

    def test_star_surface_constraints_and_palette_bounds(self):
        for change in (lambda row: row["palette_groups"][0].update(offset=2),
                       lambda row: row["layers"].update(Star=False),
                       lambda row: row["palette_groups"][0].update(node="Other")):
            row = catalogue()["celestials"][0]
            change(row)
            with self.assertRaises(ValueError):
                validate_celestial(row)

    def test_disabled_member_can_have_no_sizes(self):
        document = catalogue()
        document["celestials"][0]["sizes"] = []
        validate_definition(document)


if __name__ == "__main__":
    unittest.main()
