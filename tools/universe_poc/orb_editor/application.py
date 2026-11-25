"""HTTP-independent routes for the orb and collection editor."""

from copy import deepcopy
import json
from pathlib import Path
import threading
import uuid
from urllib.parse import unquote, urlsplit

from .preset_store import digest, encode
from .recipe_service import RecipeService
from .recipe_previews import preview_asset

ASSETS = {'/': ('index.html', 'text/html; charset=utf-8'),
          '/index.html': ('index.html', 'text/html; charset=utf-8'),
          '/app.js': ('app.js', 'text/javascript; charset=utf-8'),
          '/styles.css': ('styles.css', 'text/css; charset=utf-8'),
          '/builder_help.js': ('builder_help.js', 'text/javascript; charset=utf-8'),
          '/settings.js': ('settings.js', 'text/javascript; charset=utf-8')}


class EditorApplication:
    def __init__(self, root):
        self.root = Path(root).resolve()
        config = json.loads((self.root / 'rendering.json').read_bytes())
        self.defaults = {'source_project': config['source_project'], 'godot_executable': config['godot_executable'],
                         'seed': 1, 'generation': {key: config[key] for key in
                         ('rendering_method', 'rendering_driver', 'timeout_seconds')}}
        self.lock = threading.Lock()
        self.mutation_lock = threading.Lock()
        self.recipes = RecipeService(self.root, self.defaults)
        self.recipe_jobs = {}
        self.recipe_workers = []
        self.recipe_cancellations = {}

    def close(self):
        for cancel in self.recipe_cancellations.values():
            cancel.set()
        for worker in self.recipe_workers:
            worker.join()

    def handle_get(self, path):
        path = unquote(urlsplit(path).path)
        if path in ASSETS:
            filename, mime = ASSETS[path]
            return 200, (Path(__file__).parent / 'web' / filename).read_bytes(), mime
        if path == '/api/recipes/bootstrap':
            with self.mutation_lock:
                value = self.recipes.bootstrap()
        elif path == '/api/recipes/orb/list':
            with self.mutation_lock:
                value = {'orbs': self.recipes.orbs.list_entries()}
        elif path.startswith('/api/recipes/jobs/'):
            with self.lock:
                value = deepcopy(self.recipe_jobs[path.rsplit('/', 1)[-1]])
        elif path.startswith('/recipe-assets/'):
            return 200, self.recipe_asset(path[len('/recipe-assets/'):]).read_bytes(), 'image/png'
        elif path.startswith('/recipe-collection-assets/'):
            identity, relative = path[len('/recipe-collection-assets/'):].split('/', 1)
            return 200, self.recipes.collection_asset(identity, relative).read_bytes(), 'image/png'
        elif path.startswith('/recipe-orb-assets/'):
            identity, relative = path[len('/recipe-orb-assets/'):].split('/', 1)
            return 200, preview_asset(self.recipes.orbs, identity, relative).read_bytes(), 'image/png'
        else:
            raise FileNotFoundError('Unknown orb editor endpoint')
        return 200, encode(value), 'application/json; charset=utf-8'

    def handle_post(self, path, payload):
        if not isinstance(payload, dict):
            raise ValueError('Request must contain a JSON object')
        path = unquote(urlsplit(path).path)
        prefix = '/api/recipes/'
        if not path.startswith(prefix):
            raise FileNotFoundError('Unknown orb editor endpoint')
        with self.mutation_lock:
            result = self.recipe_post(path[len(prefix):], payload)
        return 200, encode(result), 'application/json; charset=utf-8'

    def recipe_post(self, action, payload):
        if action == "collection/member":
            return self.recipes.add_collection_member(payload["content"], payload["orb_id"],
                payload["revision"], replace=payload.get("replace", False),
                collection_id=payload.get("collection_id"), collection_revision=payload.get("collection_revision"))
        if action == "orb/extract":
            return self.recipes.extract_orb(payload["collection_id"], payload.get("collection_revision"),
                payload["orb_id"], select_revision=payload.get("select_revision", False))
        for kind in ("collection", "orb"):
            if action == kind + "/load":
                return getattr(self.recipes, "load_" + kind)(payload["id"], payload.get("revision"))
            if action == kind + "/save":
                if type(payload.get("save_as", False)) is not bool:
                    raise ValueError("save_as must be true or false")
                if kind == "collection":
                    payload["content"] = self.recipes.validate_collection_submission(payload["content"], payload.get("id"), payload.get("revision"))
                saved = getattr(self.recipes, "save_" + kind)(payload["name"], payload["content"],
                    identity=payload.get("id"), save_as=payload.get("save_as", False))
                if kind in ("collection", "orb"):
                    with self.lock:
                        jobs = deepcopy(list(self.recipe_jobs.values()))
                    retain = self.recipes.retain_previews if kind == "collection" else self.recipes.retain_orb_previews
                    return retain(saved, jobs)
                return saved
        if action == "preview":
            from .orb_model import validate_color, validate_orb
            from .recipe_renderer import preview
            orb, color, seed = deepcopy(payload["orb"]), deepcopy(payload["color"]), payload["seed"]
            self.validate_world_seed(seed)
            catalogue = self.recipes.catalogue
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
            preview_config = deepcopy(self.defaults)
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
                            frame[field + "_url"] = f"/editor/recipe-assets/{job_id}/{name}"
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
            from .orb_model import validate_orb, validate_color
            from .recipe_renderer import resolve_recipe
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
            return {"status": "cancelling"}
        raise FileNotFoundError("Unknown recipe endpoint")


    @staticmethod
    def validate_world_seed(seed):
        if type(seed) is not int or not 0 <= seed <= 2**53 - 1:
            raise ValueError("World seed must be an integer in 0..9007199254740991")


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
