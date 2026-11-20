"""Local browser editor for the universe prototype; no external services required."""

from __future__ import annotations

import argparse
import hashlib
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import logging
import math
from pathlib import Path
import re
import shutil
import sys
import threading
from urllib.parse import unquote, urlsplit
import webbrowser

sys.dont_write_bytecode = True

LOGGER = logging.getLogger("universe.web")
if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO, format="[%(asctime)s] %(message)s",
                        datefmt="%H:%M:%S", stream=sys.stdout)
    LOGGER.info("Starting universe editor with Python %s (%s)", sys.version.split()[0], sys.executable)
    LOGGER.info("Loading generator dependencies...")

from collection_store import CollectionService
from preset_store import digest, encode

if __name__ == "__main__":
    LOGGER.info("Generator dependencies loaded.")

ROOT = Path(__file__).resolve().parent
MAX_REQUEST = 128 * 1024
MAX_LOG = 32 * 1024


def read_json(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8-sig"))


def check_scalars(value: object, template: object, path: str = "config", *, enforce_readonly=True) -> None:
    """Only numeric and boolean values may change through the browser."""
    if isinstance(template, dict):
        if not isinstance(value, dict) or value.keys() != template.keys():
            raise ValueError(f"{path}: configuration fields must match config.json.")
        for key in template:
            check_scalars(value[key], template[key], f"{path}.{key}", enforce_readonly=enforce_readonly)
    elif isinstance(template, list):
        if not isinstance(value, list) or len(value) != len(template):
            raise ValueError(f"{path}: array length must match config.json.")
        for index, item in enumerate(template):
            check_scalars(value[index], item, f"{path}[{index}]", enforce_readonly=enforce_readonly)
    elif type(template) is bool:
        if type(value) is not bool:
            raise ValueError(f"{path} must be true or false.")
    elif type(template) in (int, float):
        if type(value) not in (int, float) or not math.isfinite(value):
            raise ValueError(f"{path} must be a finite number.")
        if type(template) is int and type(value) is not int:
            raise ValueError(f"{path} must be an integer.")
        if type(value) is int and abs(value) > 2**53 - 1:
            raise ValueError(f"{path} exceeds the browser's safe integer range.")
    elif type(value) is not type(template) or (enforce_readonly and value != template):
        raise ValueError(f"{path} is read-only; edit config.json to change it.")


class UniverseServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False
    allow_reuse_port = False

    def __init__(self, address: tuple[str, int], root: Path = ROOT):
        self.root = root.resolve()
        self.lock = threading.Lock()
        self.mutation_lock = threading.Lock()
        self.state = {"status": "idle", "run_id": None, "log": "", "error": None}
        self.worker = None
        self.collections = CollectionService(self.root, read_json(self.root / "config.json"))
        super().__init__(address, self.Handler)

    def server_close(self):
        self.collections.close()
        if self.worker and self.worker.is_alive():
            self.worker.join()
        super().server_close()

    def exports(self):
        result = []
        export_root = self.root / "exports"
        if export_root.resolve() != export_root:
            raise ValueError("Export root cannot be a symbolic link")
        for path in sorted(export_root.glob("*/*/*/seed_*/manifest.json")):
            try:
                if not path.resolve().is_relative_to(export_root):
                    continue
                manifest = read_json(path)
                if manifest.get("status") != "complete":
                    continue
                relative = path.parent.relative_to(export_root).as_posix()
                images = []
                for name in sorted(manifest["outputs"]):
                    image = (path.parent / name).resolve()
                    if image.suffix == ".png" and image.is_relative_to(path.parent) and image.is_file():
                        images.append(name)
                result.append({"id": relative, "manifest": manifest, "images": images})
            except (OSError, ValueError, KeyError, TypeError):
                continue
        return result

    def export_file(self, relative):
        parts = relative.split("/")
        root = self.root / "exports"
        file = (root / relative).resolve()
        if (root.resolve() != root or len(parts) < 5 or not file.is_relative_to(root)
                or any(part in ("", ".", "..") or "\\" in part or ":" in part for part in parts)
                or file.suffix not in (".png", ".json")):
            raise FileNotFoundError("Unknown export")
        folder = root.joinpath(*parts[:4])
        manifest = read_json(folder / "manifest.json")
        if manifest.get("status") != "complete":
            raise FileNotFoundError("Export is incomplete")
        name = "/".join(parts[4:])
        if name == "manifest.json":
            return file
        expected = manifest.get("outputs", {}).get(name)
        if not isinstance(expected, str):
            raise FileNotFoundError("File is not part of the completed export")
        with file.open("rb") as source:
            actual = hashlib.file_digest(source, "sha256").hexdigest()
        if actual != expected:
            raise ValueError("Export file has changed; regenerate or restore the saved output")
        return file

    def start_generation(self, preset_id, revision, seed):
        from generate import generate_universe
        with self.lock:
            if self.state["status"] == "running":
                raise RuntimeError("A universe generation is already running")
            # Pin the revision before the background worker starts.
            from preset_store import PresetStore
            store = PresetStore(self.root / "presets")
            if revision is None:
                revision = read_json(store.path(preset_id, "preset.json"))["current_revision"]
            from collection_catalogue import preflight_manifest
            readiness = preflight_manifest(store.load(preset_id, revision))
            if not readiness["ready"]:
                raise ValueError(f"Preset is not ready: {readiness}")
            if type(seed) is not int or not 0 <= seed <= 2**53 - 1:
                raise ValueError("Universe seed must be an integer in 0..9007199254740991")
            self.state = {"status": "running", "log": "", "error": None}
            def progress(message):
                with self.lock:
                    self.state["log"] = (self.state["log"] + str(message) + "\n")[-MAX_LOG:]
            def run():
                try:
                    result = generate_universe(self.root, preset_id, revision, seed, progress=progress)
                    with self.lock:
                        self.state.update(status="complete", result=result)
                except Exception as error:
                    LOGGER.exception("Universe generation failed")
                    with self.lock:
                        self.state.update(status="failed", error=str(error))
            self.worker = threading.Thread(target=run, daemon=True)
            self.worker.start()

    def post(self, path, payload):
        service = self.collections
        draft_id = payload.get("draft_id")
        if path == "/api/drafts":
            return service.create_draft(settings=read_json(self.root / "config.json"),
                                        preset_id=payload.get("preset_id"), revision=payload.get("revision"))
        if path == "/api/settings":
            check_scalars(payload["settings"], read_json(self.root / "config.json"), enforce_readonly=False)
            check_scalars(payload["settings"], service.get_draft(draft_id)["settings"])
            from generate import validate_config
            validate_config(payload["settings"])
            service.update_settings(draft_id, payload["settings"])
            return service.get_draft(draft_id)
        if path == "/api/candidates":
            return service.start_candidates(draft_id, payload["recipe"])
        if path == "/api/cancel":
            service.cancel_job(payload["job_id"])
            return {"status": "cancelling"}
        if path == "/api/accept":
            service.accept(draft_id, payload["batch_id"], payload["frames"], payload["sizes"], recipe=payload["recipe"])
            return service.get_draft(draft_id)
        if path == "/api/remove":
            service.remove(draft_id, payload["asset_id"])
            return service.get_draft(draft_id)
        if path == "/api/save":
            if type(payload.get("save_as", False)) is not bool:
                raise ValueError("save_as must be true or false")
            return service.save(draft_id, payload["name"], save_as=payload.get("save_as", False))
        if path == "/api/rebuild":
            service.rebuild(draft_id)
            return service.get_draft(draft_id)
        if path == "/api/generate":
            self.start_generation(payload["preset_id"], payload.get("revision"), payload["seed"])
            return {"status": "running"}
        raise FileNotFoundError("Unknown endpoint")

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, format: str, *args) -> None:
            LOGGER.info(format, *args)

        def log_request(self, code: int | str = "-", size: int | str = "-") -> None:
            path = urlsplit(self.path).path
            if code == 200 and path in ("/api/status", "/api/runs", "/app.js", "/styles.css"):
                return
            LOGGER.info("%s %s -> %s", self.command, self.path, code)

        def end_headers(self) -> None:
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-Content-Type-Options", "nosniff")
            self.send_header("Referrer-Policy", "no-referrer")
            self.send_header("Content-Security-Policy", "default-src 'self'; img-src 'self'; "
                             "style-src 'self'; script-src 'self'; connect-src 'self'; "
                             "object-src 'none'; base-uri 'none'; frame-ancestors 'none'")
            super().end_headers()

        def send_json(self, status: int, value: object, headers=None) -> None:
            if status >= 400 and isinstance(value, dict):
                LOGGER.warning("Request rejected: %s", value.get("error", status))
            body = json.dumps(value, ensure_ascii=False, allow_nan=False).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
            for name, header in (headers or {}).items():
                self.send_header(name, header)
            self.end_headers()
            self.wfile.write(body)

        def local_request(self) -> bool:
            port = self.server.server_port
            hosts = {f"127.0.0.1:{port}", f"localhost:{port}"}
            if self.headers.get("Host") not in hosts:
                self.send_json(403, {"error": "Only localhost requests are allowed."})
                return False
            origin = self.headers.get("Origin")
            if origin and origin != f"http://{self.headers.get('Host')}":
                self.send_json(403, {"error": "Cross-origin requests are not allowed."})
                return False
            return True

        def do_GET(self) -> None:
            if not self.local_request():
                return
            path = unquote(urlsplit(self.path).path)
            try:
                if path == "/api/config":
                    config = read_json(self.server.root / "config.json")
                    self.send_json(200, config, {"X-Universe-Defaults": digest(encode(config))})
                elif path == "/api/catalogue":
                    self.send_json(200, self.server.collections.catalogue(read_json(self.server.root / "config.json")))
                elif path == "/api/presets":
                    self.send_json(200, {"presets": self.server.collections.list_presets()})
                elif path.startswith("/api/presets/"):
                    parts = path.split("/")
                    if len(parts) != 6 or parts[4] != "revisions":
                        raise FileNotFoundError("Unknown revision")
                    from collection_catalogue import preflight_manifest
                    manifest = self.server.collections.store.load(parts[3], parts[5])
                    self.send_json(200, {"settings": manifest["settings"], "readiness": preflight_manifest(manifest)})
                elif path.startswith("/api/drafts/"):
                    parts = path.split("/")
                    service = self.server.collections
                    if len(parts) == 4:
                        value = service.get_draft(parts[3])
                    elif len(parts) == 5 and parts[4] == "preflight":
                        value = service.preflight(parts[3])
                    elif len(parts) == 6 and parts[4] == "batches":
                        value = service.get_batch(parts[3], parts[5])
                    else:
                        raise FileNotFoundError("Unknown draft resource")
                    self.send_json(200, value)
                elif path.startswith("/api/jobs/"):
                    parts = path.split("/")
                    if len(parts) != 4:
                        raise FileNotFoundError("Unknown job")
                    self.send_json(200, self.server.collections.job(parts[3]))
                elif path == "/api/status":
                    with self.server.lock:
                        state = self.server.state.copy()
                    self.send_json(200, state)
                elif path == "/api/exports":
                    self.send_json(200, {"exports": self.server.exports()})
                elif path in ("/", "/index.html", "/app.js", "/settings.js", "/builder_help.js", "/styles.css"):
                    self.send_file(self.server.root / "web" / ("index.html" if path == "/" else path[1:]))
                elif path.startswith("/assets/"):
                    parts = path.split("/", 4)
                    if len(parts) != 5:
                        raise FileNotFoundError("Unknown asset")
                    file = self.server.collections.asset_path(parts[2], parts[3], parts[4])
                    if file.suffix != ".png":
                        raise FileNotFoundError("Only image assets are served")
                    self.send_file(file)
                elif path.startswith("/exports/"):
                    relative = path[len("/exports/"):]
                    self.send_file(self.server.export_file(relative))
                else:
                    self.send_json(404, {"error": "Not found."})
            except FileNotFoundError as error:
                self.send_json(404, {"error": str(error)})
            except (ValueError, KeyError, TypeError, OverflowError) as error:
                self.send_json(400, {"error": str(error)})
            except OSError as error:
                self.send_json(500, {"error": str(error)})

        def send_file(self, path: Path) -> None:
            if not path.is_file():
                self.send_json(404, {"error": "File not found."})
                return
            content_types = {".html": "text/html; charset=utf-8", ".js": "text/javascript; charset=utf-8",
                             ".css": "text/css; charset=utf-8", ".png": "image/png",
                             ".json": "application/json; charset=utf-8", ".log": "text/plain; charset=utf-8"}
            with path.open("rb") as source:
                self.send_response(200)
                self.send_header("Content-Type", content_types[path.suffix])
                self.send_header("Content-Length", str(path.stat().st_size))
                self.end_headers()
                try:
                    shutil.copyfileobj(source, self.wfile)
                except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                    pass

        def do_POST(self) -> None:
            if not self.local_request():
                return
            path = urlsplit(self.path).path
            if path not in ("/api/generate", "/api/drafts", "/api/settings", "/api/candidates",
                            "/api/cancel", "/api/accept", "/api/remove", "/api/save", "/api/rebuild"):
                self.send_json(404, {"error": "Not found."})
                return
            if self.headers.get("X-Universe-Request") != "1":
                self.send_json(403, {"error": "Use the local universe editor for this request."})
                return
            if self.headers.get_content_type() != "application/json":
                self.send_json(415, {"error": "Expected application/json."})
                return
            try:
                length = int(self.headers.get("Content-Length", "0"))
                if not 0 < length <= MAX_REQUEST:
                    raise ValueError("Request must contain at most 128 KiB of JSON.")
                self.connection.settimeout(10)
                payload = json.loads(self.rfile.read(length))
                if not isinstance(payload, dict):
                    raise ValueError("Expected a JSON object")
                with self.server.mutation_lock:
                    if path == "/api/settings":
                        current = digest(encode(read_json(self.server.root / "config.json")))
                        if self.headers.get("X-Universe-Defaults") != current:
                            raise RuntimeError("Application defaults changed or are missing; refresh the editor before updating settings")
                    result = self.server.post(path, payload)
                self.send_json(200, result)
            except FileNotFoundError as error:
                self.send_json(404, {"error": str(error)})
            except RuntimeError as error:
                self.send_json(409, {"error": str(error)})
            except (ValueError, KeyError, TypeError, OverflowError) as error:
                self.send_json(400, {"error": str(error)})
            except OSError as error:
                self.send_json(500, {"error": str(error)})


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--no-open", action="store_true", help="Do not open the browser automatically")
    args = parser.parse_args()
    LOGGER.info("Binding local server to 127.0.0.1:%s...", args.port)
    try:
        server = UniverseServer(("127.0.0.1", args.port))
    except OSError as error:
        LOGGER.error("Could not start the local server: %s", error)
        parser.exit(1, f"Cannot start local server: {error}. Try --port 8766.\n")
    url = f"http://127.0.0.1:{server.server_port}"
    LOGGER.info("Universe editor listening at %s", url)
    if not args.no_open:
        LOGGER.info("Opening the default browser...")
        try:
            if webbrowser.open(url):
                LOGGER.info("Browser launch requested. If no window appears, open %s manually.", url)
            else:
                LOGGER.warning("Browser launch was not available. Open %s manually.", url)
        except OSError as error:
            LOGGER.warning("Browser launch failed: %s. Open %s manually.", error, url)
    else:
        LOGGER.info("Automatic browser launch disabled. Open %s manually.", url)
    LOGGER.info("Ready; waiting for Generate in the browser. This terminal stays open while serving.")
    LOGGER.info("Press Ctrl+C to stop. Successful browser status polls are omitted from this log.")
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        LOGGER.info("Stop requested.")
        if server.worker and server.worker.is_alive():
            LOGGER.info("Waiting for the current generation to finish before closing...")
            server.worker.join()
    finally:
        server.server_close()
        LOGGER.info("Universe editor stopped.")


if __name__ == "__main__":
    main()
