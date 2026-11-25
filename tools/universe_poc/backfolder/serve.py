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
import uuid
from copy import deepcopy
from datetime import datetime, timezone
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
        from recipe_service import RecipeService
        from recipe_renderer import GPU_LOCK
        self.collections.gpu_lock = GPU_LOCK
        self.recipes = RecipeService(self.root, read_json(self.root / "config.json"))
        self.recipe_jobs = {}
        self.recipe_workers = []
        self.recipe_cancellations = {}
        self.generation_cancel = threading.Event()
        super().__init__(address, self.Handler)

    def server_close(self):
        self.generation_cancel.set()
        for cancel in self.recipe_cancellations.values():
            cancel.set()
        for worker in self.recipe_workers:
            worker.join()
        self.collections.close()
        if self.worker and self.worker.is_alive():
            self.worker.join()
        super().server_close()

    def exports(self):
        result = []
        export_root = self.root / "exports"
        if export_root.resolve() != export_root:
            raise ValueError("Export root cannot be a symbolic link")
        paths = list(export_root.glob("*/*/*/seed_*/manifest.json")) + list(export_root.glob("*/manifest.json"))
        for path in sorted(paths):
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
                try:
                    completed = datetime.fromisoformat(manifest.get("completed_at"))
                    if completed.tzinfo is None:
                        completed = completed.replace(tzinfo=timezone.utc)
                except (TypeError, ValueError):
                    completed = datetime.fromtimestamp(path.stat().st_mtime, timezone.utc)
                result.append({"id": relative, "manifest": manifest, "images": images,
                               "completed_at": completed.astimezone(timezone.utc).isoformat(timespec="microseconds")})
            except (OSError, ValueError, KeyError, TypeError):
                continue
        result.sort(key=lambda entry: (entry["completed_at"], entry["id"]), reverse=True)
        return result

    def export_file(self, relative):
        parts = relative.split("/")
        root = self.root / "exports"
        file = (root / relative).resolve()
        if (root.resolve() != root or len(parts) < 2 or not file.is_relative_to(root)
                or any(part in ("", ".", "..") or "\\" in part or ":" in part for part in parts)
                or file.suffix not in (".png", ".json")):
            raise FileNotFoundError("Unknown export")
        depth = 1 if re.fullmatch(r"[a-f0-9]{16}", parts[0]) else 4
        if len(parts) <= depth:
            raise FileNotFoundError("Unknown export")
        folder = root.joinpath(*parts[:depth])
        manifest = read_json(folder / "manifest.json")
        if manifest.get("status") != "complete":
            raise FileNotFoundError("Export is incomplete")
        name = "/".join(parts[depth:])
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
        if path.startswith("/api/recipes/"):
            return self.recipe_post(path[len("/api/recipes/"):], payload)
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

    def recipe_post(self, action, payload):
        if action == "collection/member":
            return self.recipes.add_collection_member(payload["content"], payload["orb_id"],
                payload["revision"], replace=payload.get("replace", False))
        if action == "orb/extract":
            return self.recipes.extract_orb(payload["collection_id"], payload.get("collection_revision"),
                payload["orb_id"], select_revision=payload.get("select_revision", False))
        for kind in ("collection", "universe", "orb"):
            if action == kind + "/load":
                return getattr(self.recipes, "load_" + kind)(payload["id"], payload.get("revision"))
            if action == kind + "/save":
                if type(payload.get("save_as", False)) is not bool:
                    raise ValueError("save_as must be true or false")
                if kind == "collection":
                    self.recipes.validate_collection_submission(payload["content"], payload.get("id"), payload.get("revision"))
                saved = getattr(self.recipes, "save_" + kind)(payload["name"], payload["content"],
                    identity=payload.get("id"), save_as=payload.get("save_as", False))
                if kind in ("collection", "orb"):
                    with self.lock:
                        jobs = deepcopy(list(self.recipe_jobs.values()))
                    retain = self.recipes.retain_previews if kind == "collection" else self.recipes.retain_orb_previews
                    return retain(saved, jobs)
                return saved
        if action == "preview":
            from orb_model import validate_color, validate_orb
            from recipe_renderer import preview
            orb, color, seed = deepcopy(payload["orb"]), deepcopy(payload["color"]), payload["seed"]
            self.validate_world_seed(seed)
            catalogue = {item["id"]: item for item in self.recipes.bootstrap()["types"]}
            validate_color(color, catalogue)
            # Validate this construction using the requested palette, regardless of existing draft tuples.
            sample = deepcopy(orb)
            sample["tuples"] = [{"frame_index": 0, "color_preset_id": color["color_preset_id"]}]
            validate_orb(sample, {color["color_preset_id"]: color}, catalogue)
            job_id = uuid.uuid4().hex
            directory = self.root / "workspace/orb_drafts" / job_id
            if directory.resolve() != directory:
                raise ValueError("Preview workspace cannot contain symbolic links")
            directory.mkdir(parents=True)
            preview_config = read_json(self.root / "config.json")
            rendering = preview_config.get("generation", {})
            job = {"id": job_id, "status": "queued", "completed": 0, "total": 9, "frames": [],
                   "provenance": deepcopy(orb["provenance"]), "orb_preset_id": orb["orb_preset_id"],
                   "color_preset_id": color["color_preset_id"],
                   "rendering_method": rendering.get("rendering_method", "gl_compatibility"),
                   "rendering_driver": rendering.get("rendering_driver", "opengl3")}
            cancel = threading.Event()
            self.recipe_jobs[job_id] = job
            self.recipe_cancellations[job_id] = cancel
            def run_preview():
                try:
                    job["status"] = "running"
                    recipe, frames = preview(self.root, preview_config,
                                             orb, color, seed, directory, job, cancel)
                    if cancel.is_set():
                        raise InterruptedError("Preview cancelled")
                    references = {}
                    for frame in frames:
                        index = frame["frame_number"] - 1
                        for field in ("source", "thumbnail"):
                            name = f"frame_{index + 1:02d}/{field}.png"
                            references[name] = digest((directory / name).read_bytes())
                            frame[field + "_url"] = f"/recipe-assets/{job_id}/{name}"
                        frame["frame_index"] = index
                    with self.lock:
                        job.update(status="complete", completed=9, frames=frames, files=references,
                                   recipe=recipe, preview_world_seed=seed)
                except Exception as error:
                    with self.lock:
                        job.update(status="cancelled" if isinstance(error, InterruptedError) else "failed", error=str(error))
            worker = threading.Thread(target=run_preview, daemon=True)
            self.recipe_workers.append(worker)
            worker.start()
            return deepcopy(job)
        if action == "tuples/add":
            from orb_model import validate_orb, validate_color
            from recipe_renderer import resolve_recipe
            job = self.recipe_jobs.get(payload["job_id"])
            if not job or job["status"] != "complete":
                raise ValueError("Select a completed preview before adding tuples")
            orb, color = deepcopy(payload["orb"]), payload["color"]
            validate_color(color, self.recipes.catalogue)
            if (job["preview_world_seed"] != payload["seed"] or
                    job["provenance"] != orb["provenance"] or
                    resolve_recipe(orb, color, payload["seed"]) != job["recipe"]):
                raise ValueError("Construction or palette changed; regenerate the preview before adding tuples")
            frames = payload["frames"]
            if not isinstance(frames, list) or not frames or any(type(v) is not int or not 0 <= v < 9 for v in frames):
                raise ValueError("Select frame indices in 0..8")
            added, duplicates = 0, 0
            for frame in frames:
                item = {"frame_index": frame, "color_preset_id": color["color_preset_id"]}
                if item in orb["tuples"]:
                    duplicates += 1
                else:
                    orb["tuples"].append(item)
                    added += 1
            sample = deepcopy(orb)
            sample["tuples"] = [{"frame_index": frames[0], "color_preset_id": color["color_preset_id"]}]
            validate_orb(sample, {color["color_preset_id"]: color}, self.recipes.catalogue)
            return {"orb": orb, "added": added, "duplicates": duplicates}
        if action == "cancel":
            if payload.get("job_id"):
                self.recipe_cancellations[payload["job_id"]].set()
            else:
                self.generation_cancel.set()
            return {"status": "cancelling"}
        if action == "generate":
            return self.start_recipe_generation(payload)
        raise FileNotFoundError("Unknown recipe endpoint")

    @staticmethod
    def validate_world_seed(seed):
        if type(seed) is not int or not 0 <= seed <= 2**53 - 1:
            raise ValueError("World seed must be an integer in 0..9007199254740991")

    def start_recipe_generation(self, payload):
        from recipe_generate import generate_recipe_batch, validate_batch
        output_count = payload.get('output_count', 1)
        validate_batch(payload['seed'], output_count)
        collection = self.recipes.load_collection(payload["collection_id"], payload.get("collection_revision"))
        universe = self.recipes.load_universe(payload["universe_id"], payload.get("universe_revision"))
        if not collection["readiness"]["ready"]:
            raise ValueError("Collection is incomplete or invalid: " + str(collection["readiness"]))
        pinned = {"collection_id": collection["id"], "collection_revision": collection["revision"],
                  "universe_id": universe["id"], "universe_revision": universe["revision"], "seed": payload["seed"],
                  "output_count": output_count}
        with self.lock:
            if self.state["status"] == "running":
                raise RuntimeError("A universe generation is already running")
            self.generation_cancel = threading.Event()
            self.state = {"status": "running", "log": "", "error": None, "inputs": pinned}
        def progress(message):
            with self.lock:
                self.state["log"] = (self.state["log"] + str(message) + "\n")[-MAX_LOG:]
        def run():
            try:
                result = generate_recipe_batch(self.root, **pinned, progress=progress, cancel=self.generation_cancel)
                with self.lock:
                    self.state.update(status="complete", result=result)
            except Exception as error:
                LOGGER.exception("Recipe generation stopped")
                with self.lock:
                    self.state.update(status="cancelled" if isinstance(error, InterruptedError) else "failed", error=str(error))
        self.worker = threading.Thread(target=run, daemon=True)
        self.worker.start()
        return {"status": "running", "inputs": pinned}

    def recipe_asset(self, relative):
        job_id, name = relative.split("/", 1)
        job = self.recipe_jobs.get(job_id)
        if not job or job["status"] != "complete" or name not in job["files"]:
            raise FileNotFoundError("Unknown preview asset")
        root = self.root / "workspace/orb_drafts" / job_id
        file = (root / name).resolve()
        if root.resolve() != root or not file.is_relative_to(root) or digest(file.read_bytes()) != job["files"][name]:
            raise ValueError("Preview asset changed")
        return file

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
                if path == "/api/recipes/bootstrap":
                    self.send_json(200, self.server.recipes.bootstrap())
                elif path == "/api/recipes/orb/list":
                    self.send_json(200, {"orbs": self.server.recipes.orbs.list_entries()})
                elif path.startswith("/api/recipes/jobs/"):
                    with self.server.lock:
                        job = deepcopy(self.server.recipe_jobs[path.rsplit("/", 1)[-1]])
                    self.send_json(200, job)
                elif path.startswith("/recipe-assets/"):
                    self.send_file(self.server.recipe_asset(path[len("/recipe-assets/"):]))
                elif path.startswith("/recipe-collection-assets/"):
                    identity, relative = path[len("/recipe-collection-assets/"):].split("/", 1)
                    self.send_file(self.server.recipes.collection_asset(identity, relative))
                elif path.startswith("/recipe-orb-assets/"):
                    from recipe_previews import preview_asset
                    identity, relative = path[len("/recipe-orb-assets/"):].split("/", 1)
                    self.send_file(preview_asset(self.server.recipes.orbs, identity, relative))
                elif path == "/api/config":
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
                            "/api/cancel", "/api/accept", "/api/remove", "/api/save", "/api/rebuild",
                            "/api/recipes/collection/load", "/api/recipes/collection/save",
                            "/api/recipes/universe/load", "/api/recipes/universe/save",
                            "/api/recipes/orb/load", "/api/recipes/orb/save",
                            "/api/recipes/orb/extract", "/api/recipes/collection/member",
                            "/api/recipes/tuples/add",
                            "/api/recipes/preview", "/api/recipes/generate", "/api/recipes/cancel"):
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
    finally:
        server.server_close()
        LOGGER.info("Universe editor stopped.")


if __name__ == "__main__":
    main()
