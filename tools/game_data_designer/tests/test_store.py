import shutil
import sqlite3
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from unittest.mock import patch

from tools.game_data_designer.catalog import CATEGORY_DOCUMENT
from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.tests.database import SEED, StoreTest
from tools.game_data_designer.yaml_io import encode, parse_yaml


class StoreTests(StoreTest):
    def record(self, kind, key):
        return next(row for row in self.store.list_records() if row["kind"] == kind and row["key"] == key)

    def test_fresh_database_reserves_existing_export_versions_without_importing_them(self):
        existing = self.exports / "game_data_v6.1"
        existing.mkdir()
        (self.exports / "game_data_v5.99").mkdir()
        (existing / "example.yml").write_text("different data", encoding="utf-8")
        self.store.close()
        self.store = Store(self.root / "fresh.sqlite3", SEED, self.exports)
        self.assertIsNone(self.store.status()["last_export"])
        self.assertEqual([item["directory"] for item in self.store.restore_options()], ["game_data_v6.1"])
        self.assertEqual(self.store.export()["version"], "6.2")
        self.assertEqual((existing / "example.yml").read_text(encoding="utf-8"), "different data")

    def test_rename_rewrites_loadouts_and_persists_identity_after_restart(self):
        identity = self.store.snapshot()["database_id"]
        item = self.record("items", "ion_thruster")
        item["value"]["Id"] = "renamed_thruster"
        renamed = self.store.update_record(item["id"], item["value"])
        self.assertEqual(renamed["id"], item["id"])
        self.assertEqual(renamed["key"], "renamed_thruster")
        loadouts = self.store.get_document("loadouts/loadouts.yml")
        self.assertEqual(loadouts["Loadouts"][0]["Equipment"][0]["ItemId"], "renamed_thruster")
        with self.assertRaises(DesignerError):
            self.store.delete_record(item["id"])
        result = self.store.export()
        exported = parse_yaml((self.exports / result["directory"] / "config/loadouts/loadouts.yml").read_bytes())
        self.assertEqual(exported, {**loadouts, "Version": "6.1"})

        self.store.close()
        self.store = Store(self.database, self.root / "missing-seed", self.exports)
        self.assertEqual(self.store.snapshot()["database_id"], identity)
        self.assertEqual(self.record("items", "renamed_thruster")["id"], item["id"])
        self.assertEqual(self.store.get_document("loadouts/loadouts.yml"), loadouts)

    def test_oxygen_rename_updates_electrolysis_and_water_synthesis(self):
        oxygen = self.record("items", "oxygen")
        self.store.update_record(oxygen["id"], dict(oxygen["value"], Id="renamed_oxygen"))
        split = self.record("recipes", "water_electrolysis_recipe")["value"]
        synthesis = self.record("recipes", "water_recipe")["value"]
        self.assertEqual(split["AdditionalOutputs"], [{"ItemId": "renamed_oxygen", "Quantity": 1}])
        self.assertIn({"ItemId": "renamed_oxygen", "Quantity": 1}, synthesis["RequiredComponents"])

    def test_upgrade_tab_rename_follows_shards_and_stardust(self):
        tab = self.record("tabs", "upgrades")
        self.store.update_record(tab["id"], dict(tab["value"], Id="upgrade_ingredients"))
        categories = self.store.get_document("items/item_category_definitions.yml")["Categories"]
        linked = {row["Id"] for row in categories if row.get("TabCategoryId") == "upgrade_ingredients"}
        self.assertEqual(linked, {"shard", "stardust"})

    def test_category_ids_are_fixed_for_record_draft_and_document_writes(self):
        material = self.record("categories", "material")
        product = self.record("categories", "product")
        custom = dict(material["value"], Id="custom_material")
        with self.assertRaisesRegex(DesignerError, "cannot be created"):
            self.store.create_record(CATEGORY_DOCUMENT, custom)
        with self.assertRaisesRegex(DesignerError, "cannot be deleted"):
            self.store.delete_record(material["id"])
        with self.assertRaisesRegex(DesignerError, "cannot be renamed"):
            self.store.update_record(material["id"], custom)
        drafts = [dict(id=material["id"], value=product["value"]), dict(id=product["id"], value=material["value"])]
        identity = self.store.status()
        with self.assertRaisesRegex(DesignerError, "cannot be renamed"):
            self.store.commit_drafts(identity["database_id"], identity["revision"], drafts)
        document = self.store.get_document(CATEGORY_DOCUMENT)
        rows = document["Categories"]
        for invalid in (rows[:-1], [*rows, custom], [*rows[:-1], rows[0]], [*rows[:-1], custom]):
            with self.assertRaises(DesignerError):
                self.store.put_document(CATEGORY_DOCUMENT, dict(document, Categories=invalid))
        self.assertEqual(document, self.store.get_document(CATEGORY_DOCUMENT))
        self.assertEqual(identity, self.store.status())

    def test_rename_celestial_type_updates_world_references(self):
        record = self.record("celestials", "dark_celestial")
        resources = self.record("celestial_resources", "dark")
        record["value"]["GameType"] = "dark_new"
        self.store.update_record(record["id"], record["value"])
        self.assertEqual(self.store.get_document("worlds/universe.yml")["RequiredPlanets"]["medium"], "dark_new")
        self.assertEqual(self.record("celestial_resources", "dark_new")["id"], resources["id"])
        self.assertEqual(self.record("celestials", "dark_celestial")["value"]["GameType"], "dark_new")

    def test_celestial_resources_are_optional_and_cannot_define_types(self):
        resources = self.record("celestial_resources", "dark")
        with self.assertRaisesRegex(DesignerError, "unknown celestial GameType"):
            self.store.update_record(resources["id"], dict(resources["value"], GameType="unknown"))
        self.store.delete_record(resources["id"])
        self.assertEqual(self.store.get_document("worlds/universe.yml")["RequiredPlanets"]["medium"], "dark")
        self.store.create_record(resources["document"], resources["value"])

    def test_empty_resource_collection_can_create_entries_without_a_settings_draft(self):
        path = "worlds/celestial_resources.yml"
        self.store.put_document(path, dict(self.store.get_document(path), Celestials=[]))
        snapshot = self.store.snapshot()
        self.assertFalse(any(row["document"] == path for row in snapshot["records"]))
        record = self.store.create_record(path, {"GameType": "terran", "Resources": []})
        self.assertEqual("terran", record["key"])

    def test_shared_game_type_links_all_definitions_and_follows_only_a_group_rename(self):
        snapshot = self.store.snapshot()
        resources = self.record("celestial_resources", "terran")
        targets = {link["target_id"] for link in snapshot["references"]
                   if link["source_id"] == resources["id"] and link["pointer"] == ["GameType"]}
        definitions = [row for row in snapshot["records"] if row["kind"] == "celestials"
                       and row["value"]["GameType"] == "terran"]
        self.assertEqual({row["id"] for row in definitions}, targets)
        self.store.delete_record(definitions.pop()["id"])
        split = definitions.pop()
        self.store.update_record(split["id"], dict(split["value"], GameType="new_planet"))
        self.assertEqual(resources["id"], self.record("celestial_resources", "terran")["id"])
        snapshot = self.store.snapshot()
        drafts = [dict(id=row["id"], value=dict(row["value"], GameType="earthlike")) for row in definitions]
        result = self.store.commit_drafts(snapshot["database_id"], snapshot["revision"], drafts)
        self.assertEqual(resources["id"], self.record("celestial_resources", "earthlike")["id"])
        exported = parse_yaml((self.exports / result["export"]["directory"] / "config" / resources["document"]).read_bytes())
        self.assertIn(dict(resources["value"], GameType="earthlike"), exported["Celestials"])

    def test_invalid_rename_leaves_record_and_references_intact(self):
        item = self.record("items", "ion_thruster")
        item["value"]["Id"] = "renamed"
        item["value"]["Abilities"] = 42
        with self.assertRaises(DesignerError):
            self.store.update_record(item["id"], item["value"])
        self.assertEqual(self.record("items", "ion_thruster")["id"], item["id"])

        loadouts = self.store.get_document("loadouts/loadouts.yml")
        self.assertEqual(loadouts["Loadouts"][0]["Equipment"][0]["ItemId"], "ion_thruster")
        with self.assertRaises(sqlite3.IntegrityError):
            self.store._db.execute("DELETE FROM entities WHERE id = ?", (item["id"],))

        loadouts["Loadouts"][0]["Equipment"][0]["ItemId"] = "missing_item"
        with self.assertRaises(DesignerError):
            self.store.put_document("loadouts/loadouts.yml", loadouts)

    def test_delete_keeps_other_record_ids_after_array_indices_shift(self):
        records = self.store.list_records("ship_definitions.yml")
        self.store.delete_record(records[0]["id"])
        after = self.store.list_records("ship_definitions.yml")
        self.assertEqual([row["id"] for row in after], [row["id"] for row in records[1:]])
        self.assertEqual(after[0]["pointer"], ["Ships", 0])

    def test_failed_exports_preserve_existing_files_and_version(self):
        with patch.object(Path, "write_bytes", side_effect=OSError("disk full")):
            with self.assertRaises(OSError):
                self.store.export()
        self.assertEqual(list(self.exports.iterdir()), [])
        self.assertEqual(self.store.list_exports(), [])
        self.assertIsNone(self.store.status()["last_export"])

        directory = self.exports / "game_data_v6.1"
        directory.mkdir()
        sentinel = directory / "keep.txt"
        sentinel.write_text("keep", encoding="utf-8")
        with self.assertRaises(DesignerError):
            self.store.export()
        self.assertEqual(sentinel.read_text(encoding="utf-8"), "keep")
        self.assertEqual(self.store.list_exports(), [])

    def test_parallel_export_requests_get_distinct_versions(self):
        with ThreadPoolExecutor(max_workers=2) as pool:
            results = list(pool.map(lambda _: self.store.export(), range(2)))
        self.assertEqual({value["version"] for value in results}, {"6.1", "6.2"})
        with self.assertRaises(sqlite3.IntegrityError):
            self.store._db.execute("UPDATE exports SET major = 5")

    def test_interruption_immediately_after_publish_keeps_recovery_record(self):
        rename = Path.rename

        def interrupted_rename(source, target):
            rename(source, target)
            raise OSError("interrupted after publishing")

        with patch.object(Path, "rename", interrupted_rename):
            with self.assertRaises(OSError):
                self.store.export()
        self.store.close()
        self.store = Store(self.database, SEED, self.exports)
        self.assertEqual(self.store.status()["last_export"], "6.1")
        self.assertEqual(self.store.export()["version"], "6.2")

    def test_schema_and_entity_files_require_separate_directories(self):
        with self.assertRaisesRegex(DesignerError, "read-only"):
            self.store.put_document("ship_schema.yml", {})

        seed = self.root / "seed"
        seed.mkdir()
        (seed / "misplaced.yml").write_text('Version: "6.0"\n', encoding="utf-8")
        with self.assertRaisesRegex(DesignerError, "YAML must be under entities/ or schemas/"):
            Store(self.root / "new.sqlite3", seed, self.exports)

        (seed / "misplaced.yml").unlink()
        (seed / "entities").mkdir()
        path = "shard_quality_definitions.schema.yml"
        shutil.copyfile(SEED / "schemas" / path, seed / "entities" / path)
        with self.assertRaisesRegex(DesignerError, "missing schema"):
            Store(self.root / "new.sqlite3", seed, self.exports)

    def test_sqlite_enforces_version_six_quality_constraints(self):
        path = "shard_quality_definitions.yml"
        original = self.store.get_document(path)
        for field, value in (("Tier", 1.0), ("Tier", True), ("Slots", 0), ("Slots", 2147483648)):
            with self.subTest(field=field, value=value):
                document = self.store.get_document(path)
                document["ShardQualityDefinitions"][0]["ModifierSlots"][0][field] = value
                with self.assertRaises(sqlite3.IntegrityError):
                    self.store._db.execute("UPDATE files SET body_json = ? WHERE path = ?", (encode(document), path))
        for field, value in (("Version", "5.0"), ("SchemaVersion", "5.0")):
            with self.subTest(field=field):
                document = dict(original, **{field: value})
                with self.assertRaises(sqlite3.IntegrityError):
                    self.store._db.execute("UPDATE files SET body_json = ? WHERE path = ?", (encode(document), path))
        self.assertEqual(self.store.get_document(path), original)


if __name__ == "__main__":
    unittest.main()
