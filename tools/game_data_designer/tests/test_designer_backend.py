import os
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

from tools.game_data_designer.errors import DesignerError
from tools.game_data_designer.store import Store
from tools.game_data_designer.yaml_io import at_pointer


SEED = Path(os.environ.get("DESIGNER_SEED", Path(__file__).resolve().parents[3] / "sMPGWM.Game/assets/game_data"))


class DesignerBackendTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.database = self.root / "designer.sqlite3"
        self.exports = self.root / "exports"
        self.store = Store(self.database, SEED, self.exports)

    def tearDown(self):
        self.store.close()
        self.temporary.cleanup()

    def commit(self, snapshot, records):
        return self.store.commit_drafts(snapshot["database_id"], snapshot["revision"],
                                       [{"id": record["id"], "value": record["value"]} for record in records])

    @staticmethod
    def record(snapshot, kind, key):
        return next(record for record in snapshot["records"] if record["kind"] == kind and record["key"] == key)

    def test_snapshot_contains_schemas_singletons_and_resolvable_relations(self):
        snapshot = self.store.snapshot()
        self.assertEqual(len(snapshot["documents"]), 41)
        self.assertTrue(all(document["schema"] for document in snapshot["documents"]))
        records = {record["id"]: record for record in snapshot["records"]}
        self.assertIn("document:worlds/universe.yml", records)
        self.assertIn("document:trading_policy.yml", records)
        for relation in snapshot["references"]:
            self.assertEqual(at_pointer(records[relation["source_id"]]["value"], relation["pointer"]),
                             records[relation["target_id"]]["key"])

    def test_create_makes_old_commit_stale_without_losing_drafts(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        new_ship = dict(ship["value"], Name="new_ship")
        self.store.create_record("ship_definitions.yml", new_ship)
        ship["value"]["Health"] = 999
        with self.assertRaises(DesignerError) as error:
            self.commit(snapshot, [ship])
        self.assertEqual(error.exception.status_code, 409)
        self.assertIn("Stale data found", str(error.exception))
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(list(self.exports.iterdir()), [])

    def test_commit_saves_all_drafts_in_one_minor_export(self):
        self.store.export()
        snapshot = self.store.snapshot()
        first = self.record(snapshot, "ships", "fighter")
        second = self.record(snapshot, "ships", "fighter_m")
        first["value"]["Health"] = 180
        second["value"]["Health"] = 190
        result = self.commit(snapshot, [first, second])
        self.assertEqual(result["export"]["version"], "2.2")
        self.assertEqual(result["revision"], snapshot["revision"] + 1)
        self.assertEqual([ship["Health"] for ship in self.store.get_document("ship_definitions.yml")["Ships"][:2]], [180, 190])

    def test_invalid_draft_rolls_back_every_record_and_version(self):
        snapshot = self.store.snapshot()
        first = self.record(snapshot, "ships", "fighter")
        second = self.record(snapshot, "ships", "fighter_m")
        first["value"]["Health"] = 180
        second["value"]["Health"] = -1
        with self.assertRaises(DesignerError):
            self.commit(snapshot, [first, second])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(self.store.list_exports(), [])

    def test_simultaneous_renames_preserve_ids_and_update_references_once(self):
        snapshot = self.store.snapshot()
        first = self.record(snapshot, "items", "ion_thruster")
        second = self.record(snapshot, "items", "impuls_thruster")
        first["value"]["Id"] = "impuls_thruster"
        second["value"]["Id"] = "ion_thruster"
        self.commit(snapshot, [first, second])
        current = self.store.snapshot()
        self.assertEqual(self.record(current, "items", "impuls_thruster")["id"], first["id"])
        self.assertEqual(self.record(current, "items", "ion_thruster")["id"], second["id"])
        loadouts = self.store.get_document("loadouts/loadouts.yml")["Loadouts"]
        self.assertEqual(loadouts[0]["Equipment"][0]["ItemId"], "impuls_thruster")

    def test_export_failure_leaves_authored_data_and_revision_unchanged(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        ship["value"]["Health"] = 180
        with patch.object(Path, "write_bytes", side_effect=OSError("disk full")):
            with self.assertRaises(DesignerError) as error:
                self.commit(snapshot, [ship])
        self.assertEqual(error.exception.status_code, 500)
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(self.store.list_exports(), [])
        self.assertEqual(list(self.exports.iterdir()), [])

    def test_interrupted_commit_after_publication_recovers_data_and_version(self):
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        ship["value"]["Health"] = 180
        original_rename = Path.rename

        def interrupted_rename(source, target):
            original_rename(source, target)
            raise OSError("interrupted")

        with patch.object(Path, "rename", interrupted_rename):
            with self.assertRaises(DesignerError):
                self.commit(snapshot, [ship])
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.store.close()
        self.store = Store(self.database, SEED, self.exports)
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 180)
        self.assertEqual(self.store.status()["last_export"], "2.1")
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"] + 1)

    def test_restore_keeps_history_and_next_export_advances(self):
        self.store.export()
        snapshot = self.store.snapshot()
        ship = self.record(snapshot, "ships", "fighter")
        ship["value"]["Health"] = 180
        self.commit(snapshot, [ship])
        current = self.store.snapshot()
        restored = self.store.restore("game_data_v2.1", current["database_id"], current["revision"])
        self.assertEqual(restored["revision"], current["revision"] + 1)
        self.assertEqual(self.store.get_document("ship_definitions.yml")["Ships"][0]["Health"], 150)
        self.assertEqual(len(self.store.list_exports()), 2)
        result = self.store.export()
        self.assertEqual(result["version"], "2.3")
        for source in (self.exports / "game_data_v2.1").rglob('*.yml'):
            self.assertEqual(source.read_bytes().replace(b'Version: "2.1"', b'Version: "2.3"'), (self.exports / "game_data_v2.3" / source.relative_to(self.exports / "game_data_v2.1")).read_bytes())
        with self.assertRaises(DesignerError):
            self.commit(current, [ship])

    def test_restore_copied_export_sets_version_floor(self):
        self.store.export()
        shutil.copytree(self.exports / "game_data_v2.1", self.exports / "game_data_v7.2")
        snapshot = self.store.snapshot()
        options = self.store.restore_options()
        self.assertEqual(options[0]["version"], "7.2")
        self.assertFalse(options[0]["verified_history"])
        self.store.restore("game_data_v7.2", snapshot["database_id"], snapshot["revision"])
        self.assertEqual(self.store.export()["version"], "7.3")

    def test_invalid_restore_does_not_change_data(self):
        self.store.export()
        snapshot = self.store.snapshot()
        path = self.exports / "game_data_v2.1" / "ship_definitions.yml"
        path.write_text("Ships: []", encoding="utf-8")
        with self.assertRaises(DesignerError):
            self.store.restore("game_data_v2.1", snapshot["database_id"], snapshot["revision"])
        with self.assertRaises(DesignerError):
            self.store.restore("../game_data_v2.1", snapshot["database_id"], snapshot["revision"])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])

    def test_singleton_settings_can_be_drafted_and_validation_is_read_only(self):
        snapshot = self.store.snapshot()
        record = next(record for record in snapshot["records"] if record["id"] == "document:worlds/universe.yml")
        record["value"]["Seed"] = 321
        result = self.store.validate_document(record["document"], record["value"])
        self.assertTrue(result["valid"])
        self.assertEqual(self.store.snapshot()["revision"], snapshot["revision"])
        self.commit(snapshot, [record])
        self.assertEqual(self.store.get_document("worlds/universe.yml")["Seed"], 321)

    def test_database_identity_survives_restart(self):
        identity = self.store.snapshot()["database_id"]
        self.store.close()
        self.store = Store(self.database, SEED, self.exports)
        self.assertEqual(self.store.snapshot()["database_id"], identity)


if __name__ == "__main__":
    unittest.main()
