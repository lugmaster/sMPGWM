import unittest

from fastapi.testclient import TestClient

from tools.game_data_designer.app import create_app
from tools.game_data_designer.tests.database import DatabaseTest, SEED
from tools.game_data_designer.yaml_io import parse_yaml


class ApiTests(DatabaseTest):
    def setUp(self):
        super().setUp()
        app = create_app(self.database, SEED, self.exports)
        self.client = self.enterContext(TestClient(app))

    def test_mass_class_settings_in_snapshot_follow_document_edits(self):
        url = "/document?path=mass_classes.yml"
        document = self.client.get(url).json()
        document["MassClasses"][0]["RotationFactor"] = 0.41
        response = self.client.put(url, json=document)
        self.assertEqual(response.status_code, 200, response.text)
        records = self.client.get("/designer/snapshot").json()["records"]
        record = next(row for row in records if row["id"] == "document:mass_classes.yml")
        self.assertEqual(record["value"], document)

    def test_explicit_export_matches_seed_after_a_create_edit_delete_cycle(self):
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

        first = self.client.post("/exports", json={})
        self.assertEqual(first.status_code, 201, first.text)
        self.assertEqual(first.json()["version"], "5.1")
        output = self.exports / "game_data_v5.1"
        source_files = sorted((SEED / 'entities').rglob("*.yml"))
        self.assertEqual(len(list(output.rglob("*.yml"))), len(source_files))
        for source in source_files:
            self.assertEqual(parse_yaml((output / source.relative_to(SEED / 'entities')).read_bytes()),
                             {**parse_yaml(source.read_bytes()), 'Version': '5.1'}, source)

    def test_invalid_export_and_record_requests_leave_state_unchanged(self):
        self.assertEqual(self.client.post("/exports", json={"extra": True}).status_code, 422)
        self.assertEqual(self.client.post("/records", json={"document": "ship_definitions.yml", "value": []}).status_code, 422)
        self.assertEqual(self.client.get("/exports").json(), [])
        self.assertEqual(self.client.get("/document", params={"path": "missing.yml"}).status_code, 404)

        url = "/document?path=ship_definitions.yml"
        original = self.client.get(url).json()
        invalid = dict(original)
        invalid["Ships"] = [dict(original["Ships"][0], Health=-1)]
        response = self.client.put(url, json=invalid)
        self.assertIn(response.status_code, (400, 422), response.text)
        self.assertEqual(self.client.get(url).json(), original)


if __name__ == "__main__":
    unittest.main()
