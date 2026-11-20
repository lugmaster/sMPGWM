"""Local browser editor for the universe prototype; no external services required."""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import logging
import math
from pathlib import Path
import re
import shutil
import subprocess
import sys
import threading
import traceback
from urllib.parse import unquote, urlsplit
import uuid
import webbrowser

sys.dont_write_bytecode = True

LOGGER = logging.getLogger("universe.web")
if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO, format="[%(asctime)s] %(message)s",
                        datefmt="%H:%M:%S", stream=sys.stdout)
    LOGGER.info("Starting universe editor with Python %s (%s)", sys.version.split()[0], sys.executable)
    LOGGER.info("Loading generator dependencies...")

from generate import validate_config as validate_pipeline
from layout import validate_config as validate_layout

if __name__ == "__main__":
    LOGGER.info("Generator dependencies loaded.")

ROOT = Path(__file__).resolve().parent
MAX_REQUEST = 128 * 1024
MAX_LOG = 32 * 1024


def read_json(path: Path) -> dict:
    return json.loads(path.read_text(encoding="utf-8-sig"))


def check_scalars(value: object, template: object, path: str = "config") -> None:
    """Only numeric and boolean values may change through the browser."""
    if isinstance(template, dict):
        if not isinstance(value, dict) or value.keys() != template.keys():
            raise ValueError(f"{path}: configuration fields must match config.json.")
        for key in template:
            check_scalars(value[key], template[key], f"{path}.{key}")
    elif isinstance(template, list):
        if not isinstance(value, list) or len(value) != len(template):
            raise ValueError(f"{path}: array length must match config.json.")
        for index, item in enumerate(template):
            check_scalars(value[index], item, f"{path}[{index}]")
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
    elif path.startswith("config.color_schemas."):
        if not isinstance(value, str) or not re.fullmatch(r"#[0-9a-fA-F]{6}", value):
            raise ValueError(f"{path} must be a hex color.")
    elif value != template or type(value) is not type(template):
        raise ValueError(f"{path} is read-only; edit config.json to change it.")


class UniverseServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False
    allow_reuse_port = False

    def __init__(self, address: tuple[str, int], root: Path = ROOT):
        self.root = root.resolve()
        self.lock = threading.Lock()
        self.state = {"status": "idle", "run_id": None, "log": "", "error": None}
        self.worker = None
        super().__init__(address, self.Handler)

    def preset_path(self, name: str) -> Path:
        if not isinstance(name, str) or not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9 _-]{0,79}", name) or name != name.strip():
            raise ValueError("Preset names must be 1-80 letters, numbers, spaces, underscores, or hyphens; start with a letter or number.")
        if name.upper() in {"CON", "PRN", "AUX", "NUL", *[f"COM{i}" for i in range(1, 10)], *[f"LPT{i}" for i in range(1, 10)]}:
            raise ValueError("That preset name is reserved by Windows. Choose another name.")
        folder = self.root / "presets"
        path = folder / f"{name}.json"
        if folder.resolve() != folder or path.resolve() != path:
            raise ValueError("Presets must be regular files inside the presets folder.")
        return path

    def presets(self) -> list[dict]:
        folder = self.root / "presets"
        if folder.resolve() != folder:
            raise ValueError("The presets folder must remain inside the prototype.")
        result = []
        for path in sorted(folder.glob("*.json"), key=lambda item: item.name.casefold()):
            try:
                if self.preset_path(path.stem).is_file():
                    result.append({"name": path.stem})
            except ValueError:
                continue
        return result

    def load_preset(self, name: str) -> dict:
        path = self.preset_path(name)
        if not path.is_file():
            raise FileNotFoundError(f"Preset not found: {name}")
        if path.stat().st_size > MAX_REQUEST:
            raise ValueError("Preset exceeds the 128 KiB limit.")
        config = read_json(path)
        check_scalars(config, read_json(self.root / "config.json"))
        LOGGER.info("Loaded preset: %s", path)
        return {"name": name, "config": config}

    def save_preset(self, name: str, config: dict) -> dict:
        path = self.preset_path(name)
        check_scalars(config, read_json(self.root / "config.json"))
        content = json.dumps(config, indent=2, ensure_ascii=False, allow_nan=False) + "\n"
        if len(content.encode("utf-8")) > MAX_REQUEST:
            raise ValueError("Preset exceeds the 128 KiB limit.")
        with self.lock:
            path.parent.mkdir(parents=True, exist_ok=True)
            if path.exists():
                raise RuntimeError(f"Preset '{name}' already exists. Choose another name to preserve it.")
            try:
                with path.open("x", encoding="utf-8") as output:
                    output.write(content)
            except FileExistsError as error:
                raise RuntimeError(f"Preset '{name}' already exists. Choose another name.") from error
        LOGGER.info("Saved preset: %s", path)
        return {"name": name}

    def start_generation(self, config: dict) -> None:
        with self.lock:
            if self.state["status"] == "running":
                raise RuntimeError("A generation is already running. Wait for it to finish.")
            requests = self.root / "runs" / "_web_requests"
            requests.mkdir(parents=True, exist_ok=True)
            stamp = datetime.now(timezone.utc).strftime("%Y%m%d_%H%M%S_%fZ")
            config_path = requests / f"{stamp}_{uuid.uuid4().hex}.json"
            settings_json = json.dumps(config, indent=2, ensure_ascii=False) + "\n"
            config_path.write_text(settings_json, encoding="utf-8")
            LOGGER.info("Saved submitted settings: %s", config_path)
            try:
                check_scalars(config, read_json(self.root / "config.json"))
                validate_pipeline(config)
                validate_layout(config)
            except (ValueError, KeyError, TypeError, OverflowError) as error:
                log_path = config_path.with_suffix(".log")
                log_path.write_text(
                    f"Submitted UTC: {stamp}\nStatus: rejected\nStage: configuration_validation\n"
                    f"Error: {type(error).__name__}: {error}\n"
                    f"Settings file: {config_path}\nPython: {sys.version}\n"
                    f"\nSubmitted settings:\n{settings_json}\nTraceback:\n{traceback.format_exc()}",
                    encoding="utf-8")
                LOGGER.error("Configuration validation failed: %s. Diagnostic log: %s", error, log_path)
                raise ValueError(f"{error}\n\nSaved settings: {config_path}\nDiagnostic log: {log_path}") from error
            LOGGER.info("Generation accepted: seed %s, %s layout(s).", config["seed"], config["layout_count"])
            self.state = {"status": "running", "run_id": None, "log": "", "error": None}
            self.worker = threading.Thread(target=self.generate, args=(config_path,), daemon=True)
            self.worker.start()

    def generate(self, config_path: Path) -> None:
        log_path = config_path.with_suffix(".log")
        try:
            command = [sys.executable, "-B", "-u", str(self.root / "generate.py"),
                       "--config", str(config_path), "--no-open"]
            LOGGER.info("Starting generator: %s", subprocess.list2cmdline(command))
            flags = subprocess.CREATE_NO_WINDOW if sys.platform == "win32" else 0
            with log_path.open("w", encoding="utf-8") as log:
                with subprocess.Popen(command, cwd=self.root, stdout=subprocess.PIPE,
                                      stderr=subprocess.STDOUT, text=True, encoding="utf-8",
                                      errors="replace", creationflags=flags) as process:
                    for line in process.stdout:
                        LOGGER.info("%s", line.rstrip())
                        log.write(line)
                        log.flush()
                        with self.lock:
                            self.state["log"] = (self.state["log"] + line)[-MAX_LOG:]
                            if "Iteration: " in line:
                                candidate = Path(line.split("Iteration: ", 1)[1].strip()).resolve()
                                if candidate.parent == (self.root / "runs").resolve():
                                    self.state["run_id"] = candidate.name
                    code = process.wait()
            with self.lock:
                run_id = self.state["run_id"]
            manifest = read_json(self.root / "runs" / run_id / "run.json") if run_id else {}
            if code or manifest.get("status") != "complete":
                raise RuntimeError(manifest.get("error") or f"Generation failed (exit {code}). See the log below.")
            with self.lock:
                self.state["status"] = "complete"
            LOGGER.info("Generation complete: %s. Ready for another generation.", run_id)
        except Exception as error:
            LOGGER.error("Generation failed: %s. Process log: %s", error, log_path)
            with self.lock:
                self.state["status"] = "failed"
                self.state["error"] = str(error)
                self.state["log"] = (self.state["log"] + f"\n{error}\n")[-MAX_LOG:]
            with log_path.open("a", encoding="utf-8") as log:
                log.write(f"\n{error}\n")

    def runs(self) -> list[dict]:
        result = []
        for folder in sorted((self.root / "runs").glob("*"), reverse=True):
            if not folder.is_dir() or folder.is_symlink() or folder.name.startswith("_"):
                continue
            try:
                manifest = read_json(folder / "run.json")
                config = read_json(folder / "resolved_config.json")
                images = [path.name for path in sorted(folder.glob("*.png")) if path.is_file()]
                result.append({"id": folder.name, "status": manifest.get("status", "unknown"),
                               "seed": config.get("seed"), "elapsed_seconds": manifest.get("elapsed_seconds"),
                               "images": images})
            except (OSError, ValueError):
                # A running generator may be midway through writing its manifest.
                continue
        return result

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

        def send_json(self, status: int, value: object) -> None:
            if status >= 400 and isinstance(value, dict):
                LOGGER.warning("Request rejected: %s", value.get("error", status))
            body = json.dumps(value, ensure_ascii=False, allow_nan=False).encode("utf-8")
            self.send_response(status)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(body)))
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
                    self.send_json(200, read_json(self.server.root / "config.json"))
                elif path == "/api/presets":
                    self.send_json(200, {"presets": self.server.presets()})
                elif path.startswith("/api/presets/"):
                    self.send_json(200, self.server.load_preset(path[len("/api/presets/"):]))
                elif path == "/api/status":
                    with self.server.lock:
                        state = self.server.state.copy()
                    self.send_json(200, state)
                elif path == "/api/runs":
                    self.send_json(200, {"runs": self.server.runs()})
                elif path in ("/", "/index.html", "/app.js", "/styles.css"):
                    filename = "index.html" if path == "/" else path[1:]
                    self.send_file(self.server.root / "web" / filename)
                elif path.startswith("/runs/"):
                    parts = path.split("/")
                    if len(parts) != 4 or any(not part or part in (".", "..") or "\\" in part or ":" in part
                                              for part in parts[2:]):
                        self.send_json(404, {"error": "Output not found."})
                        return
                    folder = (self.server.root / "runs" / parts[2]).resolve()
                    file = (folder / parts[3]).resolve()
                    if (folder.parent != (self.server.root / "runs").resolve() or file.parent != folder
                            or parts[2].startswith("_") or file.suffix not in (".png", ".json", ".log")
                            or not (folder / "run.json").is_file()):
                        self.send_json(404, {"error": "Output not found."})
                        return
                    self.send_file(file)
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
            if path not in ("/api/generate", "/api/presets"):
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
                expected = {"name", "config"} if path == "/api/presets" else {"config"}
                if not isinstance(payload, dict) or set(payload) != expected:
                    raise ValueError(f"Expected a JSON object containing {', '.join(sorted(expected))}.")
                if path == "/api/presets":
                    self.send_json(201, self.server.save_preset(payload["name"], payload["config"]))
                else:
                    self.server.start_generation(payload["config"])
                    self.send_json(202, {"status": "running"})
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
