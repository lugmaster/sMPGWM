import os
import shutil
import sqlite3
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from unittest.mock import patch

from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.yaml_io import encode, parse_yaml


SEED = Path(os.environ.get("DESIGNER_SEED", Path(__file__).resolve().parents[3] / "sMPGWM.Game/assets/game_data"))


class StoreTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.database = self.root / "designer.sqlite3"
        self.exports = self.root / "exports"
        self.store = Store(self.database, SEED, self.exports)

    def tearDown(self):
        self.store.close()
        self.temporary.cleanup()

    def record(self, kind, key):
        return next(row for row in self.store.list_records() if row["kind"] == kind and row["key"] == key)

    def test_import_and_export_are_byte_identical_and_explicit(self):
        self.assertEqual(list(self.exports.iterdir()), [])
        self.assertIsNone(self.store.status()["last_export"])
        result = self.store.export()
        self.assertEqual(result["version"], "3.1")
        destination = self.exports / result["directory"]
        originals = {path.relative_to(SEED / "entities"): {**parse_yaml(path.read_bytes()), "Version": "3.1"} for path in (SEED / "entities").rglob("*.yml")}
        actual = {path.relative_to(destination): parse_yaml(path.read_bytes()) for path in destination.rglob("*") if path.is_file()}
        self.assertEqual(originals, actual)
        self.assertEqual(result["file_count"], len(originals))

    def test_successful_exports_increment_version_three_revisions(self):
        self.assertEqual(self.store.export()["version"], "3.1")
        self.assertEqual(self.store.export()["version"], "3.2")
        self.assertEqual(self.store.export()["version"], "3.3")

    def test_fresh_database_reserves_existing_export_versions_without_importing_them(self):
        existing = self.exports / "game_data_v3.1"
        existing.mkdir()
        (existing / "example.yml").write_text("different data", encoding="utf-8")
        self.store.close()
        self.store = Store(self.root / "fresh.sqlite3", SEED, self.exports)
        self.assertIsNone(self.store.status()["last_export"])
        self.assertEqual(self.store.export()["version"], "3.2")
        self.assertEqual((existing / "example.yml").read_text(encoding="utf-8"), "different data")

    def test_restart_keeps_changes_and_does_not_read_seed_again(self):
        record = self.record("ships", "fighter")
        record["value"]["Health"] = 175
        self.store.update_record(record["id"], record["value"])
        self.store.export()
        self.store.close()
        self.store = Store(self.database, self.root / "missing-seed", self.exports)
        self.assertEqual(self.record("ships", "fighter")["value"]["Health"], 175)
        self.assertEqual(self.store.export()["version"], "3.2")

    def test_crud_is_persistent_without_generating_yaml(self):
        value = self.record("ships", "fighter")["value"]
        value["Name"] = "new_fighter"
        created = self.store.create_record("ship_definitions.yml", value)
        self.assertEqual(self.record("ships", "new_fighter")["id"], created["id"])
        value["Health"] = 200
        self.store.update_record(created["id"], value)
        self.store.delete_record(created["id"])
        self.assertFalse(any(row["key"] == "new_fighter" for row in self.store.list_records()))
        self.assertEqual(list(self.exports.iterdir()), [])

    def test_rename_updates_references_and_keeps_internal_id(self):
        item = self.record("items", "ion_thruster")
        usages = self.store._db.execute("SELECT count(*) FROM entity_references WHERE target_id = ?", (item["id"],)).fetchone()[0]
        self.assertGreater(usages, 0)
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
        self.assertEqual(exported, {**loadouts, "Version": "3.1"})

    def test_rename_celestial_type_updates_world_references(self):
        record = self.record("celestial_types", "dark")
        record["value"]["GameType"] = "dark_new"
        self.store.update_record(record["id"], record["value"])
        self.assertEqual(self.store.get_document("worlds/universe.yml")["RequiredPlanets"]["medium"], "dark_new")
        visuals = self.store.get_document("worlds/celestial_definitions.yml")["Celestials"]
        self.assertTrue(any(value["GameType"] == "dark_new" for value in visuals))

    def test_validation_failure_rolls_back_whole_edit(self):
        record = self.record("ships", "fighter")
        before = self.store.get_document("ship_definitions.yml")
        record["value"]["Health"] = -1
        with self.assertRaises(DesignerError) as error:
            self.store.update_record(record["id"], record["value"])
        self.assertEqual(error.exception.status_code, 422)
        self.assertEqual(self.store.get_document("ship_definitions.yml"), before)
        item = self.record("items", "ion_thruster")
        item["value"]["Id"] = "renamed"
        item["value"]["AbilityIds"] = 42
        with self.assertRaises(DesignerError):
            self.store.update_record(item["id"], item["value"])
        self.assertEqual(self.record("items", "ion_thruster")["id"], item["id"])

    def test_schema_check_is_enforced_by_sqlite(self):
        value = self.store.get_document("ship_definitions.yml")
        value["Ships"][0]["Health"] = -1
        with self.assertRaises(sqlite3.IntegrityError):
            self.store._db.execute("UPDATE files SET body_json = ? WHERE path = 'ship_definitions.yml'", (encode(value),))

    def test_database_foreign_key_blocks_referenced_record_deletion(self):
        item = self.record("items", "ion_thruster")
        with self.assertRaises(sqlite3.IntegrityError):
            self.store._db.execute("DELETE FROM entities WHERE id = ?", (item["id"],))

    def test_document_edit_rejects_broken_references(self):
        value = self.store.get_document("loadouts/loadouts.yml")
        value["Loadouts"][0]["Equipment"][0]["ItemId"] = "missing_item"
        with self.assertRaises(DesignerError):
            self.store.put_document("loadouts/loadouts.yml", value)

    def test_delete_keeps_other_record_ids_after_array_indices_shift(self):
        records = self.store.list_records("ship_definitions.yml")
        self.store.delete_record(records[0]["id"])
        after = self.store.list_records("ship_definitions.yml")
        self.assertEqual([row["id"] for row in after], [row["id"] for row in records[1:]])
        self.assertEqual(after[0]["pointer"], ["Ships", 0])

    def test_failed_export_does_not_consume_a_version_or_leave_files(self):
        with patch.object(Path, "write_bytes", side_effect=OSError("disk full")):
            with self.assertRaises(OSError):
                self.store.export()
        self.assertEqual(list(self.exports.iterdir()), [])
        self.assertEqual(self.store.list_exports(), [])
        self.assertEqual(self.store.export()["version"], "3.1")

    def test_existing_directory_is_never_overwritten(self):
        directory = self.exports / "game_data_v3.1"
        directory.mkdir()
        sentinel = directory / "keep.txt"
        sentinel.write_text("keep", encoding="utf-8")
        with self.assertRaises(DesignerError):
            self.store.export()
        self.assertEqual(sentinel.read_text(encoding="utf-8"), "keep")
        self.assertEqual(self.store.list_exports(), [])

    def test_restart_recovers_export_published_before_database_commit(self):
        self.store.export()
        self.store._db.execute("UPDATE exports SET state = 'pending'")
        self.store.close()
        self.store = Store(self.database, SEED, self.exports)
        self.assertEqual(self.store.status()["last_export"], "3.1")
        self.assertEqual(self.store.export()["version"], "3.2")

    def test_parallel_export_requests_get_distinct_versions(self):
        with ThreadPoolExecutor(max_workers=2) as pool:
            results = list(pool.map(lambda _: self.store.export(), range(2)))
        self.assertEqual({value["version"] for value in results}, {"3.1", "3.2"})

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
        self.assertEqual(self.store.status()["last_export"], "3.1")
        self.assertEqual(self.store.export()["version"], "3.2")

    def test_schema_files_are_read_only(self):
        with self.assertRaises(DesignerError):
            self.store.put_document("ship_schema.yml", {})

    def test_seed_requires_separate_entity_and_schema_directories(self):
        seed = self.root / "seed"
        shutil.copytree(SEED, seed)
        (seed / "misplaced.yml").write_text('Version: "3.0"\n', encoding="utf-8")
        with self.assertRaisesRegex(DesignerError, "YAML must be under entities/ or schemas/"):
            Store(self.root / "new.sqlite3", seed, self.exports)

    def test_seed_classifies_by_directory_not_schema_filename(self):
        seed = self.root / "seed"
        shutil.copytree(SEED, seed)
        source = seed / "schemas/shard_quality_definitions.schema.yml"
        source.rename(seed / "entities/shard_quality_definitions.schema.yml")
        with self.assertRaisesRegex(DesignerError, "missing schema"):
            Store(self.root / "new.sqlite3", seed, self.exports)

    def test_sqlite_enforces_version_three_quality_constraints(self):
        path = "shard_quality_definitions.yml"
        original = self.store.get_document(path)
        for field, value in (("Tier", 1.0), ("Tier", True), ("Slots", 0), ("Slots", 2147483648)):
            with self.subTest(field=field, value=value):
                document = self.store.get_document(path)
                document["ShardQualityDefinitions"][0]["ModifierSlots"][0][field] = value
                with self.assertRaises(sqlite3.IntegrityError):
                    self.store._db.execute("UPDATE files SET body_json = ? WHERE path = ?", (encode(document), path))
        for field, value in (("Version", "2.0"), ("SchemaVersion", "2.0")):
            with self.subTest(field=field):
                document = dict(original, **{field: value})
                with self.assertRaises(sqlite3.IntegrityError):
                    self.store._db.execute("UPDATE files SET body_json = ? WHERE path = ?", (encode(document), path))
        self.assertEqual(self.store.get_document(path), original)

    def test_export_database_constraint_rejects_other_major_versions(self):
        self.store.export()
        with self.assertRaises(sqlite3.IntegrityError):
            self.store._db.execute("UPDATE exports SET major = 2")


if __name__ == "__main__":
    unittest.main()
