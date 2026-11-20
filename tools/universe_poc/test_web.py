"""Exercise the local browser API without starting Godot or changing real runs."""

import copy
import http.client
import json
from pathlib import Path
import tempfile
import threading
import time
import unittest
from urllib.parse import quote

from serve import UniverseServer


class UniverseWebTests(unittest.TestCase):
    def setUp(self):
        prototype = Path(__file__).resolve().parent
        temporary_parent = prototype / "runs"
        temporary_parent.mkdir(exist_ok=True)
        self.temporary = tempfile.TemporaryDirectory(prefix="web_test_", dir=temporary_parent)
        self.root = Path(self.temporary.name)
        self.original = (prototype / "config.json").read_bytes()
        (self.root / "config.json").write_bytes(self.original)
        self.config = json.loads(self.original)
        (self.root / "web").mkdir()
        (self.root / "web" / "index.html").write_text("<!doctype html><title>Universe</title>", encoding="utf-8")
        (self.root / "generate.py").write_text('''import argparse
import json
from pathlib import Path
import sys
import time

parser = argparse.ArgumentParser()
parser.add_argument("--config", required=True)
parser.add_argument("--no-open", action="store_true")
args = parser.parse_args()
assert args.no_open, "Browser generation must not launch an external viewer"
root = Path(__file__).resolve().parent
config_path = Path(args.config)
if not config_path.is_absolute():
    config_path = root / config_path
config = json.loads(config_path.read_text(encoding="utf-8"))
if config["seed"] == 45:
    print("Configuration failed before iteration creation", flush=True)
    raise SystemExit(2)
run = root / "runs" / ("20260101_000000_000000Z_seed_" + str(config["seed"]))
run.mkdir(parents=True)
(run / "input_config.json").write_bytes(config_path.read_bytes())
(run / "resolved_config.json").write_text(json.dumps(config), encoding="utf-8")
(run / "invocation.json").write_text(json.dumps(sys.argv), encoding="utf-8")
print("[   0.00s] Iteration: " + str(run), flush=True)
if config["seed"] == 44:
    deadline = time.monotonic() + 8
    while not (root / "release").exists() and time.monotonic() < deadline:
        time.sleep(0.02)
failed = config["seed"] == 43
manifest = {"status": "failed" if failed else "complete", "elapsed_seconds": 0.1,
            "outputs": [] if failed else ["overview.png", "universe_01_screen.png", "universe_01.png"]}
if failed:
    manifest["error"] = "Deliberate renderer failure"
    (run / "error.log").write_text("Deliberate renderer failure", encoding="utf-8")
else:
    for name in manifest["outputs"]:
        (run / name).write_bytes(b"\\x89PNG\\r\\n\\x1a\\nfixture")
(run / "run.json").write_text(json.dumps(manifest), encoding="utf-8")
print("Deliberate renderer failure" if failed else "Complete.", flush=True)
raise SystemExit(1 if failed else 0)
''', encoding="utf-8")
        self.server = UniverseServer(("127.0.0.1", 0), root=self.root)
        self.port = self.server.server_address[1]
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()

    def tearDown(self):
        (self.root / "release").touch()
        try:
            self.wait_for_completion()
        finally:
            self.server.shutdown()
            self.server.server_close()
            self.thread.join(timeout=5)
            self.temporary.cleanup()

    def request(self, method, path, body=None, headers=None):
        connection = http.client.HTTPConnection("127.0.0.1", self.port, timeout=5)
        try:
            connection.request(method, path, body=body, headers=headers or {})
            response = connection.getresponse()
            return response.status, dict(response.getheaders()), response.read()
        finally:
            connection.close()

    def get_json(self, path):
        status, _, body = self.request("GET", path)
        self.assertEqual(status, 200, body)
        return json.loads(body)

    def generate(self, config=None, headers=None):
        request_headers = {"Content-Type": "application/json", "X-Universe-Request": "1"}
        if headers:
            request_headers.update(headers)
        return self.request("POST", "/api/generate", json.dumps({"config": config or self.config}), request_headers)

    def save_preset(self, name, config=None, headers=None):
        request_headers = {"Content-Type": "application/json", "X-Universe-Request": "1"}
        if headers:
            request_headers.update(headers)
        return self.request("POST", "/api/presets", json.dumps({
            "name": name, "config": self.config if config is None else config,
        }), request_headers)

    def wait_for_completion(self):
        deadline = time.monotonic() + 10
        while time.monotonic() < deadline:
            status = self.get_json("/api/status")
            if status["status"] != "running":
                return status
            time.sleep(0.02)
        self.fail("Generation did not complete within the test deadline")

    def test_scalar_edits_generate_preserved_inputs_and_browser_images(self):
        self.assertEqual(self.get_json("/api/config"), self.config)
        self.config["seed"] = 42
        self.config["layout_count"] = 1
        self.config["preview"]["draw_grid"] = False
        self.config["universe"]["horizontal_stretch"] = 1.7
        self.config["size_sets"]["large"]["planet_count"] = [4, 5]
        status, _, body = self.generate()
        self.assertEqual(status, 202, body)
        completed = self.wait_for_completion()
        self.assertEqual(completed["status"], "complete", completed)
        self.assertIn("Complete.", completed["log"])
        run = self.root / "runs" / completed["run_id"]
        self.assertEqual(json.loads((run / "input_config.json").read_text()), self.config)
        self.assertEqual((self.root / "config.json").read_bytes(), self.original)
        history = self.get_json("/api/runs")["runs"]
        self.assertEqual(len(history), 1)
        self.assertEqual(history[0]["id"], completed["run_id"])
        self.assertEqual(history[0]["seed"], 42)
        self.assertIn("overview.png", history[0]["images"])
        status, headers, image = self.request("GET", f"/runs/{completed['run_id']}/overview.png")
        self.assertEqual(status, 200)
        self.assertTrue(headers["Content-Type"].startswith("image/png"))
        self.assertTrue(image.startswith(b"\x89PNG"))

    def test_invalid_schema_paths_and_geometry_are_rejected(self):
        cases = []
        changed = copy.deepcopy(self.config)
        changed["godot_executable"] = "arbitrary-program.exe"
        cases.append(changed)
        changed = copy.deepcopy(self.config)
        changed["size_sets"]["small"]["placement_bands"][0]["id"] = "renamed"
        cases.append(changed)
        changed = copy.deepcopy(self.config)
        del changed["preview"]["draw_grid"]
        cases.append(changed)
        changed = copy.deepcopy(self.config)
        changed["universe"]["height_world"] = 100000
        cases.append(changed)
        changed = copy.deepcopy(self.config)
        changed["size_sets"]["small"]["placement_bands"][0]["count"] = 5
        cases.append(changed)
        changed = copy.deepcopy(self.config)
        changed["seed"] = True
        cases.append(changed)
        for config in cases:
            with self.subTest(config=config):
                status, _, body = self.generate(config)
                self.assertEqual(status, 400, body)
        self.assertEqual(self.get_json("/api/status")["status"], "idle")
        self.assertEqual((self.root / "config.json").read_bytes(), self.original)

    def test_only_one_generation_can_run_at_a_time(self):
        self.config["seed"] = 44
        self.assertEqual(self.generate()[0], 202)
        self.assertEqual(self.generate()[0], 409)
        self.assertEqual(self.get_json("/api/status")["status"], "running")
        (self.root / "release").touch()
        self.assertEqual(self.wait_for_completion()["status"], "complete")

    def test_rejected_placement_band_settings_are_preserved_with_diagnostics(self):
        self.config["seed"] = 42
        self.config["layout_count"] = 2
        self.config["preview"]["draw_grid"] = False
        self.config["size_sets"]["small"]["count"] = 18
        runs = self.root / "runs"
        runs.mkdir()
        latest = runs / "latest.txt"
        latest.write_text("previous-successful-iteration\n", encoding="utf-8")
        latest_bytes = latest.read_bytes()
        initial_status = self.get_json("/api/status")
        preserved = {}

        for attempt in range(2):
            status, _, body = self.generate()
            self.assertEqual(status, 400, body)
            error = json.loads(body)["error"]
            self.assertIn("small.placement_bands counts must sum to 18.", error)
            requests = runs / "_web_requests"
            configs = sorted(requests.glob("*.json"))
            self.assertEqual(len(configs), attempt + 1)
            self.assertEqual(len(list(requests.glob("*.log"))), attempt + 1)
            for config_path in configs:
                self.assertEqual(json.loads(config_path.read_text(encoding="utf-8")), self.config)
                log_path = config_path.with_suffix(".log")
                log = log_path.read_text(encoding="utf-8")
                self.assertIn("small.placement_bands counts must sum to 18.", log)
                self.assertIn("configuration_validation", log)
                self.assertIn("UTC", log)
                self.assertIn("Traceback (most recent call last):", log)
                self.assertIn(json.dumps(self.config, indent=2), log)
                for path in (config_path, log_path):
                    content = path.read_bytes()
                    if path in preserved:
                        self.assertEqual(content, preserved[path])
                    else:
                        preserved[path] = content
                        self.assertIn(path.name, error)

        self.assertEqual(self.get_json("/api/status"), initial_status)
        self.assertIsNone(self.server.worker)
        self.assertEqual(self.get_json("/api/runs"), {"runs": []})
        self.assertEqual(set(path.name for path in runs.iterdir()), {"_web_requests", "latest.txt"})
        self.assertEqual(latest.read_bytes(), latest_bytes)
        self.assertEqual((self.root / "config.json").read_bytes(), self.original)

    def test_second_server_cannot_share_the_same_port(self):
        with self.assertRaises(OSError):
            duplicate = UniverseServer(("127.0.0.1", self.port), root=self.root)
            duplicate.server_close()

    def test_presets_preserve_incomplete_geometry_without_generating(self):
        self.assertEqual(self.get_json("/api/presets"), {"presets": []})
        self.config["seed"] = 42
        self.config["preview"]["draw_grid"] = False
        self.config["size_sets"]["small"]["count"] = 18
        runs = self.root / "runs"
        runs.mkdir(exist_ok=True)
        latest = runs / "latest.txt"
        latest.write_text("previous-successful-iteration\n", encoding="utf-8")
        initial_status = self.get_json("/api/status")

        status, _, body = self.save_preset("Spacing study")
        self.assertEqual(status, 201, body)
        self.assertEqual(json.loads(body)["name"], "Spacing study")
        stored = self.root / "presets" / "Spacing study.json"
        self.assertEqual(json.loads(stored.read_text(encoding="utf-8")), self.config)
        loaded = self.get_json("/api/presets/Spacing%20study")
        self.assertEqual(loaded["name"], "Spacing study")
        self.assertEqual(loaded["config"], self.config)
        self.assertEqual([preset["name"] for preset in self.get_json("/api/presets")["presets"]],
                         ["Spacing study"])
        self.assertEqual(self.get_json("/api/status"), initial_status)
        self.assertIsNone(self.server.worker)
        self.assertEqual(set(path.name for path in runs.iterdir()), {"latest.txt"})
        self.assertEqual(latest.read_text(encoding="utf-8"), "previous-successful-iteration\n")
        self.assertEqual((self.root / "config.json").read_bytes(), self.original)

    def test_presets_do_not_overwrite_an_existing_name(self):
        self.assertEqual(self.save_preset("Keep this")[0], 201)
        stored = self.root / "presets" / "Keep this.json"
        original_bytes = stored.read_bytes()
        original_config = copy.deepcopy(self.config)
        self.config["seed"] = 73
        status, _, body = self.save_preset("Keep this")
        self.assertEqual(status, 409, body)
        self.assertEqual(stored.read_bytes(), original_bytes)
        self.assertEqual(self.get_json("/api/presets/Keep%20this")["config"], original_config)
        self.assertEqual(self.save_preset("Keep this v2")[0], 201)
        self.assertEqual(self.get_json("/api/presets/Keep%20this%20v2")["config"], self.config)

    def test_presets_reject_unsafe_names_config_changes_and_foreign_writes(self):
        for name in ("", "../escape", "folder/name", "C:\\temp", "CON", "NUL", "LPT1", "a" * 81):
            with self.subTest(name=name):
                status, _, body = self.save_preset(name)
                self.assertEqual(status, 400, body)
        changed = copy.deepcopy(self.config)
        changed["godot_executable"] = "arbitrary-program.exe"
        self.assertEqual(self.save_preset("Changed executable", changed)[0], 400)
        del changed["godot_executable"]
        self.assertEqual(self.save_preset("Missing field", changed)[0], 400)
        for headers in ({"X-Universe-Request": ""}, {"Origin": "https://example.com"}):
            with self.subTest(headers=headers):
                self.assertEqual(self.save_preset("Foreign", headers=headers)[0], 403)
        for name in ("../config", "..\\config"):
            status, _, body = self.request("GET", "/api/presets/" + quote(name, safe=""))
            self.assertIn(status, (400, 404), body)
        self.assertEqual(list((self.root / "presets").glob("*.json")), [])
        self.assertFalse((self.root / "escape.json").exists())
        self.assertEqual((self.root / "config.json").read_bytes(), self.original)

    def test_presets_report_missing_corrupt_and_incompatible_files(self):
        status, _, body = self.request("GET", "/api/presets/Missing")
        self.assertEqual(status, 404, body)
        presets = self.root / "presets"
        presets.mkdir(exist_ok=True)
        (presets / "Corrupt.json").write_text("{broken json", encoding="utf-8")
        (presets / "Incompatible.json").write_text('{"seed": 42}', encoding="utf-8")
        for name in ("Corrupt", "Incompatible"):
            status, _, body = self.request("GET", "/api/presets/" + name)
            self.assertEqual(status, 400, body)
            self.assertTrue(json.loads(body)["error"])
        self.assertIsNone(self.server.worker)
        self.assertEqual((self.root / "config.json").read_bytes(), self.original)

    def test_failed_generation_retains_error_and_run_history(self):
        self.config["seed"] = 43
        self.assertEqual(self.generate()[0], 202)
        status = self.wait_for_completion()
        self.assertEqual(status["status"], "failed")
        self.assertIn("Deliberate renderer failure", status["log"])
        self.assertTrue(status["error"])
        history = self.get_json("/api/runs")["runs"]
        self.assertEqual(history[0]["status"], "failed")
        response, _, log = self.request("GET", f"/runs/{status['run_id']}/error.log")
        self.assertEqual(response, 200)
        self.assertIn(b"Deliberate renderer failure", log)

    def test_failure_before_iteration_does_not_reuse_previous_run(self):
        self.config["seed"] = 42
        self.assertEqual(self.generate()[0], 202)
        previous = self.wait_for_completion()
        (self.root / "runs" / "latest.txt").write_text(str(self.root / "runs" / previous["run_id"]))
        self.config["seed"] = 45
        self.assertEqual(self.generate()[0], 202)
        status = self.wait_for_completion()
        self.assertEqual(status["status"], "failed")
        self.assertIsNone(status["run_id"])
        self.assertIn("before iteration", status["log"])

    def test_foreign_requests_cannot_start_generation(self):
        for headers in (
            {"Origin": "https://example.com"},
            {"Host": "example.com"},
            {"X-Universe-Request": ""},
        ):
            with self.subTest(headers=headers):
                self.assertEqual(self.generate(headers=headers)[0], 403)
        self.assertEqual(self.get_json("/api/status")["status"], "idle")

    def test_file_routes_do_not_expose_project_or_renderer_files(self):
        run = self.root / "runs" / "sample"
        (run / "renderer").mkdir(parents=True)
        (run / "renderer" / "secret.json").write_text("private")
        (self.root / "private.json").write_text("private")
        for path in (
            "/config.json",
            "/runs/../private.json",
            "/runs/%2e%2e/private.json",
            "/runs/sample/../../private.json",
            "/runs/sample/renderer/secret.json",
            "/runs/sample/%2e%2e%5c%2e%2e%5cprivate.json",
        ):
            with self.subTest(path=path):
                status, _, body = self.request("GET", path)
                self.assertIn(status, (400, 403, 404), body)
                self.assertNotEqual(body, b"private")


if __name__ == "__main__":
    unittest.main()
