import os
from pathlib import Path
import tempfile
import unittest

from fastapi.testclient import TestClient

from tools.game_data_designer.app import create_app, movement_factors
from tools.game_data_designer.yaml_io import parse_yaml


class ApiTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        root = Path(self.temporary.name)
        self.exports = root / "exports"
        self.seed = Path(os.environ.get("DESIGNER_SEED", Path(__file__).resolve().parents[3] / "sMPGWM.Game/assets/game_data"))
        self.app = create_app(root / "designer.sqlite3", self.seed, self.exports)
        self.client = TestClient(self.app)
        self.client.__enter__()
        self.addCleanup(self.client.__exit__, None, None, None)

    def test_only_general_movement_factors_are_read(self):
        config = Path(self.temporary.name) / "config.cfg"
        self.assertIsNone(movement_factors(config))
        config.write_text("[general]\nrotation_mass_factor = 1.2;\nfriction_mass_factor = .75;\n"
                          "server_ip_address = localhost\n[other]\nrotation_mass_factor = 100;\n")
        self.assertEqual(movement_factors(config), {"rotation_mass_factor": 1.2, "friction_mass_factor": .75})
        config.write_text("[general]\nrotation_mass_factor = nan;\nfriction_mass_factor = .75;\n")
        self.assertIsNone(movement_factors(config))

    def test_reads_and_crud_do_not_export(self):
        self.assertEqual(self.client.get("/health").status_code, 200)
        response = self.client.get("/records", params={"document": "ship_definitions.yml"})
        self.assertEqual(response.status_code, 200)
        ships = response.json()
        ship = ships[0]["value"].copy()
        ship["Name"] = "api_test_ship"
        created = self.client.post("/records", json={"document": "ship_definitions.yml", "value": ship})
        self.assertEqual(created.status_code, 201, created.text)
        record_id = created.json()["id"]
        ship["Health"] = 200
        updated = self.client.put(f"/records/{record_id}", json=ship)
        self.assertEqual(updated.status_code, 200, updated.text)
        self.assertEqual(updated.json()["value"]["Health"], 200)
        self.assertEqual(self.client.delete(f"/records/{record_id}").status_code, 204)
        self.assertEqual(self.client.get("/exports").json(), [])
        self.assertEqual(list(self.exports.glob("game_data_v*")), [])

    def test_explicit_export_is_exact_then_versions_advance(self):
        first = self.client.post("/exports", json={})
        self.assertEqual(first.status_code, 201, first.text)
        self.assertEqual(first.json()["version"], "3.1")
        output = self.exports / "game_data_v3.1"
        source_files = sorted((self.seed / 'entities').rglob("*.yml"))
        self.assertEqual(len(list(output.rglob("*.yml"))), len(source_files))
        for source in source_files:
            self.assertEqual(parse_yaml((output / source.relative_to(self.seed / 'entities')).read_bytes()),
                             {**parse_yaml(source.read_bytes()), 'Version': '3.1'})
        second = self.client.post("/exports", json={})
        self.assertEqual(second.json()["version"], "3.2")
        third = self.client.post("/exports", json={})
        self.assertEqual(third.json()["version"], "3.3")

    def test_invalid_export_and_record_requests_leave_state_unchanged(self):
        for body in ({"major": False}, {"major": True}, {"major": "false"}, {"major": 1}, {"extra": True}):
            self.assertEqual(self.client.post("/exports", json=body).status_code, 422)
        self.assertEqual(self.client.post("/records", json={"document": "ship_definitions.yml", "value": []}).status_code, 422)
        self.assertEqual(self.client.get("/exports").json(), [])
        self.assertEqual(self.client.get("/document", params={"path": "missing.yml"}).status_code, 404)

    def test_invalid_document_update_reports_error_and_preserves_data(self):
        url = "/document?path=ship_definitions.yml"
        original = self.client.get(url).json()
        invalid = dict(original)
        invalid["Ships"] = [dict(original["Ships"][0], Health=-1)]
        response = self.client.put(url, json=invalid)
        self.assertIn(response.status_code, (400, 422), response.text)
        self.assertEqual(self.client.get(url).json(), original)


if __name__ == "__main__":
    unittest.main()
