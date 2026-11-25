"""HTTP boundary tests for curated authoring, with isolated storage."""
import http.client
import hashlib
import json
import os
from datetime import datetime, timezone
from pathlib import Path
import tempfile
import threading
import unittest

from serve import UniverseServer


class UniverseWebTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        prototype = Path(__file__).resolve().parent
        (self.root / "config.json").write_bytes((prototype / "config.json").read_bytes())
        (self.root / "web").mkdir()
        (self.root / "web/index.html").write_text("<!doctype html><title>Workshop</title>")
        self.server = UniverseServer(("127.0.0.1", 0), self.root)
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.defaults_fingerprint = ""
        self.request("/api/config")

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join()
        self.temporary.cleanup()

    def request(self, path, payload=None, headers=None):
        connection = http.client.HTTPConnection("127.0.0.1", self.server.server_port)
        values = {"Content-Type": "application/json", "X-Universe-Request": "1",
                  "X-Universe-Defaults": self.defaults_fingerprint}
        values.update(headers or {})
        connection.request("GET" if payload is None else "POST", path,
                           body=None if payload is None else json.dumps(payload), headers=values)
        response = connection.getresponse()
        if path == "/api/config" and response.status == 200:
            self.defaults_fingerprint = response.getheader("X-Universe-Defaults")
        body = response.read()
        connection.close()
        return response.status, json.loads(body) if body.startswith(b"{") else body

    def test_draft_save_load_revision_and_save_as(self):
        status, draft = self.request("/api/drafts", {})
        self.assertEqual(status, 200)
        self.assertFalse(draft["readiness"]["ready"])
        status, saved = self.request("/api/save", {"draft_id": draft["id"], "name": "Example"})
        self.assertEqual(status, 200)
        status, loaded = self.request("/api/drafts", saved)
        self.assertEqual(status, 200)
        self.assertEqual(draft["settings"], loaded["settings"])
        _, copy = self.request("/api/save", {"draft_id": loaded["id"], "name": "Copy", "save_as": True})
        self.assertNotEqual(saved["preset_id"], copy["preset_id"])
        self.assertEqual(saved["revision"], copy["revision"])
        _, listing = self.request("/api/presets")
        self.assertEqual(len(listing["presets"]), 2)

    def test_localhost_protections_and_paths(self):
        self.assertEqual(self.request("/api/config", headers={"Host": "evil.example"})[0], 403)
        self.assertEqual(self.request("/api/drafts", {}, {"Origin": "https://evil.example"})[0], 403)
        self.assertEqual(self.request("/api/drafts", {}, {"X-Universe-Request": "0"})[0], 403)
        self.assertEqual(self.request("/assets/draft/../config.json")[0], 400)
        self.assertEqual(self.request("/exports/../../config.json")[0], 404)
        self.assertEqual(self.request("/runs/old/map.png")[0], 404)

    def test_catalogue_and_settings_validation(self):
        status, catalogue = self.request("/api/catalogue")
        self.assertEqual(status, 200)
        self.assertEqual(len(catalogue["sizes"]), 4)
        self.assertEqual(len(catalogue["types"]), 10)
        _, draft = self.request("/api/drafts", {})
        draft["settings"]["source_project"] = "somewhere else"
        self.assertEqual(self.request("/api/settings", {"draft_id": draft["id"], "settings": draft["settings"]})[0], 400)
        self.assertEqual(self.request("/api/candidates", {"draft_id": draft["id"], "recipe": {"role": "suns", "type": "asteroid"}})[0], 400)

    def test_stale_defaults_and_geometry_rejected_without_mutating_draft(self):
        _, draft = self.request("/api/drafts", {})
        settings = draft["settings"]
        settings["size_sets"]["large"]["count"] = 4
        self.assertEqual(self.request("/api/settings", {"draft_id": draft["id"], "settings": settings})[0], 400)
        _, saved = self.request("/api/drafts/" + draft["id"])
        self.assertEqual(saved["settings"]["size_sets"]["large"]["count"], 3)
        current = json.loads((self.root / "config.json").read_bytes())
        current["seed"] += 1
        (self.root / "config.json").write_text(json.dumps(current))
        status, failure = self.request("/api/settings", {"draft_id": draft["id"], "settings": saved["settings"]})
        self.assertEqual(status, 409)
        self.assertIn("refresh", failure["error"])
        self.request("/api/config")
        self.assertEqual(self.request("/api/settings", {"draft_id": draft["id"], "settings": saved["settings"]})[0], 200)
        _, new_draft = self.request("/api/drafts", {})
        self.assertEqual(new_draft["settings"]["seed"], current["seed"])

    def test_imported_machine_paths_are_preserved_but_not_editable(self):
        _, draft = self.request("/api/drafts", {})
        stored = self.server.collections.get_draft(draft["id"])
        stored["settings"]["source_project"] = "missing-on-this-machine"
        self.server.collections._write_draft(stored)
        settings = stored["settings"]
        settings["layout_count"] = 2
        self.assertEqual(self.request("/api/settings", {"draft_id": draft["id"], "settings": settings})[0], 200)
        settings["source_project"] = "different-path"
        self.assertEqual(self.request("/api/settings", {"draft_id": draft["id"], "settings": settings})[0], 400)

    def test_exports_only_serve_manifest_owned_verified_files(self):
        relative = "a" * 32 + "/" + "b" * 64 + "/curated-1/seed_1"
        folder = self.root / "exports" / relative
        folder.mkdir(parents=True)
        data = b"PNG test data"
        (folder / "overview.png").write_bytes(data)
        (folder / "unlisted.png").write_bytes(data)
        manifest = {"status": "complete", "outputs": {"overview.png": hashlib.sha256(data).hexdigest()}}
        (folder / "manifest.json").write_text(json.dumps(manifest))
        self.assertEqual(self.request("/exports/" + relative + "/overview.png"), (200, data))
        self.assertEqual(self.request("/exports/" + relative + "/unlisted.png")[0], 404)
        _, listing = self.request("/api/exports")
        self.assertEqual(listing["exports"][0]["images"], ["overview.png"])
        (folder / "overview.png").write_bytes(b"changed")
        self.assertEqual(self.request("/exports/" + relative + "/overview.png")[0], 400)

    def test_exports_use_completion_times_and_list_newest_first(self):
        paths = []
        cases = (
            ('a' * 16, 'complete', '2026-11-21T12:00:00+02:00', 8),
            ('b' * 16, 'complete', None, 11),
            ('c' * 16, 'complete', 'invalid', 9),
            ('d' * 16, 'running', None, 12),
        )
        for identity, status, completed_at, hour in cases:
            folder = self.root / 'exports' / identity
            folder.mkdir(parents=True)
            manifest = {'status': status, 'outputs': {}}
            if completed_at is not None:
                manifest['completed_at'] = completed_at
            path = folder / 'manifest.json'
            path.write_text(json.dumps(manifest))
            modified = datetime(2026, 11, 21, hour, tzinfo=timezone.utc).timestamp()
            os.utime(path, (modified, modified))
            paths.append((path, path.read_bytes()))

        status, listing = self.request('/api/exports')
        self.assertEqual(status, 200)
        entries = listing['exports']
        self.assertEqual([entry['id'] for entry in entries], ['b' * 16, 'a' * 16, 'c' * 16])
        for entry, hour in zip(entries, (11, 10, 9)):
            actual = datetime.fromisoformat(entry['completed_at'])
            self.assertEqual(actual, datetime(2026, 11, 21, hour, tzinfo=timezone.utc))
        for path, original in paths:
            self.assertEqual(path.read_bytes(), original)

    def test_deleted_preset_and_invalid_save_as(self):
        self.assertEqual(self.request("/api/drafts", {"preset_id": "d" * 32})[0], 404)
        _, draft = self.request("/api/drafts", {})
        self.assertEqual(self.request("/api/save", {"draft_id": draft["id"], "name": "Test", "save_as": "false"})[0], 400)


if __name__ == "__main__":
    unittest.main()
