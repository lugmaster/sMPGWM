import http.client
import json
from pathlib import Path
import tempfile
import threading
import unittest

from serve import ExporterServer
from test_definition_store import catalogue


class FakePreviews:
    def types(self):
        return [{"id": "star", "name": "Star"}]

    def start(self, celestial):
        self.celestial = celestial
        return {"id": "test_preview", "status": "queued"}

    def status(self, identity):
        return {"id": identity, "status": "cancelled" if getattr(self, "cancelled", False) else "queued"}

    def cancel(self, identity):
        self.cancelled = True

    def close(self):
        pass


class ServerTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        (self.root / "web").mkdir()
        (self.root / "web/index.html").write_text("Celestial Exporter")
        self.previews = FakePreviews()
        self.server = ExporterServer(("127.0.0.1", 0), self.root, self.previews)
        self.worker = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.worker.start()

    def tearDown(self):
        self.server.shutdown()
        self.worker.join()
        self.server.server_close()
        self.temporary.cleanup()

    def request(self, method, path, payload=None, headers=None):
        connection = http.client.HTTPConnection("127.0.0.1", self.server.server_port)
        base = {"Content-Type": "application/json", "X-Celestial-Request": "1"}
        if headers:
            base.update(headers)
        connection.request(method, path, body=None if payload is None else json.dumps(payload), headers=base)
        response = connection.getresponse()
        data = response.read()
        result = json.loads(data) if response.getheader("Content-Type").startswith("application/json") else data.decode()
        connection.close()
        return response.status, result

    def test_catalogue_http_workflow_and_preview_contract(self):
        self.assertEqual(self.request("GET", "/"), (200, "Celestial Exporter"))
        status, boot = self.request("GET", "/api/bootstrap")
        self.assertEqual(status, 200)
        self.assertEqual(boot["definitions"], [])
        self.assertEqual(boot["types"], self.previews.types())
        document = catalogue()
        status, saved = self.request("POST", "/api/definitions/save", {"key": None, "save_as": False, **document})
        self.assertEqual(status, 200)
        self.assertEqual(self.request("GET", "/api/definitions/current_game"), (200, saved))
        status, result = self.request("POST", "/api/export", {"key": "current_game"})
        self.assertEqual(status, 200)
        self.assertEqual(result["path"], "export/celestial_definitions.yml")
        status, job = self.request("POST", "/api/preview", {"celestial": document["celestials"][0]})
        self.assertEqual(status, 200)
        self.assertEqual(self.previews.celestial, document["celestials"][0])
        self.assertEqual(self.request("GET", "/api/previews/test_preview"), (200, job))
        self.assertEqual(self.request("POST", "/api/preview/cancel", {"id": job["id"]})[1]["status"], "cancelled")
        self.assertEqual(self.request("POST", "/api/definitions/delete", {"key": "current_game"}),
                         (200, {"deleted": "current_game"}))
        self.assertEqual(self.request("GET", "/api/definitions/current_game")[0], 404)

    def test_old_generator_and_editor_routes_are_absent(self):
        for path in ("/editor/", "/api/config", "/api/generation-settings"):
            with self.subTest(path=path):
                self.assertEqual(self.request("GET", path)[0], 404)
        self.assertEqual(self.request("POST", "/api/generate", {})[0], 404)

    def test_invalid_payloads_and_cross_origin_requests_are_rejected(self):
        for headers in ({"X-Celestial-Request": ""}, {"Origin": "https://example.com"}, {"Host": "example.com"}):
            with self.subTest(headers=headers):
                self.assertEqual(self.request("POST", "/api/export", {"key": "current_game"}, headers)[0], 403)
        self.assertEqual(self.request("POST", "/api/export", [], {})[0], 400)
        self.assertEqual(self.request("POST", "/api/export", {}, {"Content-Type": "text/plain"})[0], 415)
        self.assertEqual(self.request("GET", "/api/definitions/../../outside")[0], 400)


if __name__ == "__main__":
    unittest.main()
