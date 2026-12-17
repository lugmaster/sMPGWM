import shutil
import sqlite3
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from unittest.mock import patch

from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.tests.database import SEED, StoreTest
from tools.game_data_designer.yaml_io import encode, parse_yaml


class StoreTests(StoreTest):
    def record(self, kind, key):
        return next(row for row in self.store.list_records() if row["kind"] == kind and row["key"] == key)

    def test_fresh_database_reserves_existing_export_versions_without_importing_them(self):
        existing = self.exports / "game_data_v4.1"
        existing.mkdir()
        (existing / "example.yml").write_text("different data", encoding="utf-8")
        self.store.close()
        self.store = Store(self.root / "fresh.sqlite3", SEED, self.exports)
        self.assertIsNone(self.store.status()["last_export"])
        self.assertEqual(self.store.export()["version"], "4.2")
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
        exported = parse_yaml((self.exports / result["directory"] / "loadouts/loadouts.yml").read_bytes())
        self.assertEqual(exported, {**loadouts, "Version": "4.1"})

        self.store.close()
        self.store = Store(self.database, self.root / "missing-seed", self.exports)
        self.assertEqual(self.store.snapshot()["database_id"], identity)
        self.assertEqual(self.record("items", "renamed_thruster")["id"], item["id"])
        self.assertEqual(self.store.get_document("loadouts/loadouts.yml"), loadouts)

    def test_rename_celestial_type_updates_world_references(self):
        record = self.record("celestial_types", "dark")
        record["value"]["GameType"] = "dark_new"
        self.store.update_record(record["id"], record["value"])
        self.assertEqual(self.store.get_document("worlds/universe.yml")["RequiredPlanets"]["medium"], "dark_new")
        visuals = self.store.get_document("worlds/celestial_definitions.yml")["Celestials"]
        self.assertTrue(any(value["GameType"] == "dark_new" for value in visuals))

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

        directory = self.exports / "game_data_v4.1"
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
        self.assertEqual({value["version"] for value in results}, {"4.1", "4.2"})
        with self.assertRaises(sqlite3.IntegrityError):
            self.store._db.execute("UPDATE exports SET major = 3")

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
        self.assertEqual(self.store.status()["last_export"], "4.1")
        self.assertEqual(self.store.export()["version"], "4.2")

    def test_schema_and_entity_files_require_separate_directories(self):
        with self.assertRaisesRegex(DesignerError, "read-only"):
            self.store.put_document("ship_schema.yml", {})

        seed = self.root / "seed"
        seed.mkdir()
        (seed / "misplaced.yml").write_text('Version: "4.0"\n', encoding="utf-8")
        with self.assertRaisesRegex(DesignerError, "YAML must be under entities/ or schemas/"):
            Store(self.root / "new.sqlite3", seed, self.exports)

        (seed / "misplaced.yml").unlink()
        (seed / "entities").mkdir()
        path = "shard_quality_definitions.schema.yml"
        shutil.copyfile(SEED / "schemas" / path, seed / "entities" / path)
        with self.assertRaisesRegex(DesignerError, "missing schema"):
            Store(self.root / "new.sqlite3", seed, self.exports)

    def test_sqlite_enforces_version_four_quality_constraints(self):
        path = "shard_quality_definitions.yml"
        original = self.store.get_document(path)
        for field, value in (("Tier", 1.0), ("Tier", True), ("Slots", 0), ("Slots", 2147483648)):
            with self.subTest(field=field, value=value):
                document = self.store.get_document(path)
                document["ShardQualityDefinitions"][0]["ModifierSlots"][0][field] = value
                with self.assertRaises(sqlite3.IntegrityError):
                    self.store._db.execute("UPDATE files SET body_json = ? WHERE path = ?", (encode(document), path))
        for field, value in (("Version", "3.0"), ("SchemaVersion", "3.0")):
            with self.subTest(field=field):
                document = dict(original, **{field: value})
                with self.assertRaises(sqlite3.IntegrityError):
                    self.store._db.execute("UPDATE files SET body_json = ? WHERE path = ?", (encode(document), path))
        self.assertEqual(self.store.get_document(path), original)


if __name__ == "__main__":
    unittest.main()
