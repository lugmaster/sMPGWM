"""Draft authoring and immutable curated preset publication."""

from copy import deepcopy
import io
import json
import math
from pathlib import Path
import re
import threading
import time
import uuid

import PIL
from PIL import Image

from collection_catalogue import ROLES, SIZES, preflight_manifest, texture_pixels, read_types
from collection_renderer import capture
from collection_metrics import peak_memory_bytes
from preset_store import PresetStore, digest, encode

ROOT = Path(__file__).resolve().parent


def identifier(value):
    if not isinstance(value, str) or not re.fullmatch(r"[a-f0-9]{32}", value):
        raise ValueError("Invalid server-owned ID")
    return value


def atomic_json(path, value):
    import os
    import tempfile
    path.parent.mkdir(parents=True, exist_ok=True)
    descriptor, temporary = tempfile.mkstemp(dir=path.parent, suffix=".tmp")
    try:
        with os.fdopen(descriptor, "wb") as stream:
            stream.write(encode(value))
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        if Path(temporary).exists():
            Path(temporary).unlink()


class CollectionService:
    def __init__(self, root, defaults):
        self.root = Path(root).resolve()
        self.defaults = deepcopy(defaults)
        self.store = PresetStore(self.root / "presets")
        self.types = json.loads((ROOT / "collection_types.json").read_text(encoding="utf-8"))
        source = Path(self.defaults.get("source_project", ""))
        if (source / "Planets/Planet.gd").is_file():
            self.types = read_types(source)
        self.jobs = {}
        self.workers = {}
        self.cancellations = {}
        self.gpu_lock = threading.Lock()
        self.lock = threading.RLock()

    def catalogue(self, settings=None):
        settings = settings or self.defaults
        sizes = []
        for size in SIZES:
            sizes.append({"id": size,
                          "diameters": {role: settings["size_sets"][size][f"{role[:-1]}_diameter_world"] for role in ROLES},
                          "pixels": {role: texture_pixels(settings, role, size) for role in ROLES}})
        return {"types": deepcopy(self.types), "sizes": sizes, "source_resolution": 4096}

    def _draft_root(self, draft_id):
        path = self.root / "workspace/drafts" / identifier(draft_id)
        if path.resolve() != path:
            raise ValueError("Draft root cannot contain symbolic links")
        return path

    def _draft_file(self, draft_id, relative):
        root = self._draft_root(draft_id)
        if not isinstance(relative, str) or not re.fullmatch(r"[a-zA-Z0-9_./-]+", relative) or any(
                part in ("", ".", "..") or part.endswith(".") for part in relative.split("/")):
            raise ValueError("Invalid draft-relative file reference")
        path = (root / relative).resolve()
        if not path.is_relative_to(root):
            raise ValueError("Reference escapes draft")
        return path

    def _write_draft(self, draft):
        atomic_json(self._draft_root(draft["id"]) / "draft.json", draft)
        return draft

    def get_draft(self, draft_id):
        draft = json.loads(self._draft_file(draft_id, "draft.json").read_bytes())
        if draft.get("id") != draft_id or draft.get("format_version") != 1:
            raise ValueError("Invalid draft manifest")
        draft["readiness"] = preflight_manifest(draft)
        return draft

    def create_draft(self, settings=None, preset_id=None, revision=None):
        with self.lock:
            draft = {"id": uuid.uuid4().hex, "preset_id": preset_id, "settings": deepcopy(settings or self.defaults),
                     "entries": [], "files": [], "batches": [], "format_version": 1}
            if preset_id:
                manifest = self.store.load(preset_id, revision)
                draft.update({key: deepcopy(manifest[key]) for key in ("settings", "entries", "files")})
                for reference in draft["files"]:
                    target = self._draft_file(draft["id"], "accepted/" + reference["path"])
                    target.parent.mkdir(parents=True, exist_ok=True)
                    target.write_bytes(self.store.path(preset_id, reference["path"]).read_bytes())
            self._write_draft(draft)
            return self.get_draft(draft["id"])

    def update_settings(self, draft_id, settings):
        with self.lock:
            self.catalogue(settings)
            draft = self.get_draft(draft_id)
            draft["settings"] = deepcopy(settings)
            self._write_draft(draft)
            return self.get_draft(draft_id)

    def normalize_recipe(self, recipe):
        role, kind = recipe.get("role"), recipe.get("type")
        if role not in ROLES or kind not in ROLES[role]:
            raise ValueError("Choose an allowed type for this body role")
        specification = next(item for item in self.types if item["id"] == kind)
        defaults = {layer["id"]: layer["default_enabled"] for layer in specification["layers"]}
        layers = recipe.get("layers", defaults)
        if not isinstance(layers, dict) or layers.keys() != defaults.keys() or any(
                type(enabled) is not bool for enabled in layers.values()):
            raise ValueError("Layers must contain exactly this type's layer names and boolean checkbox states")
        layers = {name: layers[name] for name in defaults}
        colors = recipe.get("colors", specification["colors"])
        if not isinstance(colors, list) or len(colors) != len(specification["colors"]) or any(
                not isinstance(value, str) or not re.fullmatch(r"#[a-fA-F0-9]{6}([a-fA-F0-9]{2})?", value) for value in colors):
            raise ValueError("Palette must contain exactly the type's editable hex color slots")
        seed = recipe.get("seed", 1)
        if type(seed) is not int or not 0 <= seed <= 2**31 - 1:
            raise ValueError("Asset seed must be an integer in 0..2147483647")
        dither = recipe.get("dither", False)
        if type(dither) is not bool:
            raise ValueError("Dither must be boolean")
        rotation = recipe.get("rotation_radians", 0.0)
        light = recipe.get("light_origin", [1.0, 0.5])
        if type(rotation) not in (int, float) or not math.isfinite(rotation):
            raise ValueError("Base orientation must be finite")
        if not isinstance(light, list) or len(light) != 2 or any(type(v) not in (int, float) or not math.isfinite(v) for v in light):
            raise ValueError("Lighting must have two finite coordinates")
        colors = [value.lower() + ("ff" if len(value) == 7 else "") for value in colors]
        palette_name = recipe.get("palette_name", "")
        if not isinstance(palette_name, str) or (palette_name and not re.fullmatch(r"[a-zA-Z0-9_-]{1,40}", palette_name)):
            raise ValueError("Palette label must use up to 40 letters, numbers, underscores, or hyphens")
        return {"role": role, "type": kind, "scene": specification["scene"], "seed": seed, "colors": colors,
                "palette_name": palette_name, "palette_label": palette_name or "palette_" + digest(encode(colors))[:8],
                "palette_groups": specification["palette_groups"], "layers": layers,
                "dither": dither, "rotation_radians": float(rotation), "light_origin": light,
                "source_resolution": 4096, "role_compatibility": specification["roles"]}

    def start_candidates(self, draft_id, recipe):
        with self.lock:
            draft = self.get_draft(draft_id)
            normalized = self.normalize_recipe(recipe)
            batch_id, job_id = uuid.uuid4().hex, uuid.uuid4().hex
            directory = self._draft_file(draft_id, "candidates/" + batch_id)
            directory.mkdir(parents=True)
            batch = {"id": batch_id, "recipe": normalized, "status": "queued", "frames": []}
            atomic_json(directory / "batch.json", batch)
            draft["batches"].append(batch_id)
            self._write_draft(draft)
            job = {"id": job_id, "draft_id": draft_id, "batch_id": batch_id, "status": "queued", "completed": 0, "total": 9}
            self.jobs[job_id] = job
            cancel = threading.Event()
            self.cancellations[job_id] = cancel
            worker = threading.Thread(target=self._capture, args=(directory, batch, job, cancel), daemon=True)
            self.workers[job_id] = worker
            worker.start()
            return deepcopy(job)

    def close(self):
        for cancel in self.cancellations.values():
            cancel.set()
        for worker in self.workers.values():
            worker.join(timeout=40)

    def _capture(self, directory, batch, job, cancel):
        try:
            with self.gpu_lock:
                if cancel.is_set():
                    raise InterruptedError("Candidate capture cancelled")
                job["status"] = "running"
                recipe, frames = capture(self.root, self.defaults, directory, batch["recipe"], job, cancel)
                if cancel.is_set():
                    raise InterruptedError("Candidate capture cancelled")
                for frame in frames:
                    prefix = f"candidates/{batch['id']}/frame_{frame['frame_number']:02d}"
                    frame.update({"source": prefix + "/source.png", "thumbnail": prefix + "/thumbnail.png"})
                batch.update({"recipe": recipe, "frames": frames, "status": "complete"})
                atomic_json(directory / "batch.json", batch)
                job.update({"status": "complete", "completed": 9})
        except Exception as error:
            status = "cancelled" if isinstance(error, InterruptedError) else "failed"
            batch.update({"status": status, "error": str(error)})
            atomic_json(directory / "batch.json", batch)
            job.update({"status": status, "error": str(error)})
        atomic_json(self.root / "diagnostics/collection_jobs" / job["id"] / "job.json", job)

    def job(self, job_id):
        return deepcopy(self.jobs[identifier(job_id)])

    def cancel_job(self, job_id):
        self.cancellations[identifier(job_id)].set()
        return self.job(job_id)

    def get_batch(self, draft_id, batch_id):
        draft = self.get_draft(draft_id)
        if identifier(batch_id) not in draft["batches"]:
            raise ValueError("Batch does not belong to draft")
        return json.loads(self._draft_file(draft_id, f"candidates/{batch_id}/batch.json").read_bytes())

    def _stage(self, draft, relative, data):
        path = self._draft_file(draft["id"], "accepted/" + relative)
        path.parent.mkdir(parents=True, exist_ok=True)
        if path.exists() and path.read_bytes() != data:
            raise ValueError("Staged asset identity collision")
        if not path.exists():
            path.write_bytes(data)
        reference = {"path": relative, "sha256": digest(data)}
        if reference not in draft["files"]:
            draft["files"].append(reference)

    def _derivative(self, draft, source, source_path, recipe, size):
        role = recipe["role"]
        pixels = texture_pixels(draft["settings"], role, size)
        diameter = draft["settings"]["size_sets"][size][f"{role[:-1]}_diameter_world"]
        resize = {"method": "Pillow LANCZOS", "version": PIL.__version__, "pixels": pixels}
        identity = digest(encode([source, role, size, diameter, resize]))
        prefix = f"collections/{role}/{size}/{recipe['type']}/{identity}"
        source_file = self._draft_file(draft["id"], "accepted/" + source_path)
        with Image.open(source_file) as original:
            image = original.resize((pixels, pixels), Image.Resampling.LANCZOS) if pixels != 4096 else original.copy()
            buffer = io.BytesIO()
            image.save(buffer, format="PNG")
            data = buffer.getvalue()
            self._stage(draft, prefix + "/sprite.png", data)
            image.thumbnail((192, 192), Image.Resampling.LANCZOS)
            buffer = io.BytesIO()
            image.save(buffer, format="PNG")
            self._stage(draft, prefix + "/thumbnail.png", buffer.getvalue())
        entry = {"asset_id": identity, "source_id": source, "role": role, "size_category": size,
                 "type": recipe["type"], "display_name": f"{recipe['type']}_{recipe['palette_label']}_{recipe['frame_number']:02d}",
                 "diameter_world": diameter, "dimensions": [pixels, pixels], "sprite": prefix + "/sprite.png",
                 "thumbnail": prefix + "/thumbnail.png", "source": source_path, "recipe": recipe,
                 "sha256": digest(data), "resize": resize, "source_sha256": digest(source_file.read_bytes())}
        self._stage(draft, prefix + "/asset.json", encode(entry))
        if not any(item["asset_id"] == identity for item in draft["entries"]):
            draft["entries"].append(entry)

    def accept(self, draft_id, batch_id, frames, sizes, recipe=None):
        with self.lock:
            draft, batch = self.get_draft(draft_id), self.get_batch(draft_id, batch_id)
            if batch["status"] != "complete":
                raise ValueError("Only completed batches can be accepted")
            if recipe is not None and self.normalize_recipe(recipe) != self.normalize_recipe(batch["recipe"]):
                raise ValueError("Builder settings changed; regenerate before accepting frames")
            if not isinstance(frames, list) or not frames or any(type(frame) is not int or not 1 <= frame <= 9 for frame in frames):
                raise ValueError("Select frame numbers in 1..9")
            if not isinstance(sizes, list) or not sizes or any(size not in SIZES for size in sizes):
                raise ValueError("Select predefined size categories")
            for number in sorted(set(frames)):
                frame = batch["frames"][number - 1]
                data = self._draft_file(draft_id, frame["source"]).read_bytes()
                if digest(data) != frame["sha256"]:
                    raise ValueError("Candidate source has changed")
                full_recipe = {**batch["recipe"], "frame_number": number, "phase": (number - 1) / 9}
                source = digest(encode([full_recipe, frame["sha256"]]))
                prefix = f"sources/{full_recipe['type']}/{source}"
                self._stage(draft, prefix + "/source.png", data)
                self._stage(draft, prefix + "/recipe.json", encode(full_recipe))
                for size in sorted(set(sizes)):
                    self._derivative(draft, source, prefix + "/source.png", full_recipe, size)
            license_path = self._draft_root(draft_id) / "candidates" / batch_id / "LICENSE.PixelPlanets"
            self._stage(draft, "attribution/LICENSE.PixelPlanets", license_path.read_bytes())
            self._write_draft(draft)
            return self.get_draft(draft_id)

    def remove(self, draft_id, asset_id):
        with self.lock:
            draft = self.get_draft(draft_id)
            draft["entries"] = [item for item in draft["entries"] if item["asset_id"] != asset_id]
            self._write_draft(draft)
            return self.get_draft(draft_id)

    def rebuild(self, draft_id):
        with self.lock:
            draft = self.get_draft(draft_id)
            old = draft["entries"]
            draft["entries"] = []
            for item in old:
                self._derivative(draft, item["source_id"], item["source"], item["recipe"], item["size_category"])
            self._write_draft(draft)
            return self.get_draft(draft_id)

    def preflight(self, draft_id):
        return preflight_manifest(self.get_draft(draft_id))

    def save(self, draft_id, name, save_as=False):
        with self.lock:
            started = time.monotonic()
            if type(save_as) is not bool:
                raise ValueError("Save As must be boolean")
            if not isinstance(name, str) or not name.strip() or len(name) > 120:
                raise ValueError("Preset name must contain 1..120 characters")
            draft = self.get_draft(draft_id)
            if preflight_manifest(draft)["stale"]:
                raise ValueError("Body sizes changed; rebuild draft derivatives before saving")
            preset = uuid.uuid4().hex if save_as or not draft["preset_id"] else draft["preset_id"]
            needed = {"attribution/LICENSE.PixelPlanets"} if draft["entries"] else set()
            for entry in draft["entries"]:
                needed.update((entry["source"], entry["sprite"], entry["thumbnail"],
                               entry["source"].replace("source.png", "recipe.json"),
                               entry["sprite"].replace("sprite.png", "asset.json")))
            files = []
            for reference in draft["files"]:
                if reference["path"] not in needed:
                    continue
                data = self._draft_file(draft_id, "accepted/" + reference["path"]).read_bytes()
                if digest(data) != reference["sha256"]:
                    raise ValueError("Accepted draft file changed")
                files.append(self.store.write(preset, reference["path"], data))
            if {item["path"] for item in files} != needed:
                raise ValueError("Draft is missing required asset files")
            revision = self.store.save(preset, name.strip(), draft["settings"], draft["entries"], files)
            draft["preset_id"] = preset
            self._write_draft(draft)
            atomic_json(self.root / "diagnostics/collection_jobs" / ("save_" + uuid.uuid4().hex) / "metrics.json",
                        {"save_seconds": time.monotonic() - started, "asset_count": len(draft["entries"]),
                         "preset_id": preset, "revision": revision,
                         "authoring_process_peak_working_set_bytes": peak_memory_bytes()})
            return {"preset_id": preset, "revision": revision}

    def list_presets(self):
        result = []
        for path in sorted((self.root / "presets").glob("*/preset.json")):
            try:
                identifier(path.parent.name)
                header = json.loads(path.read_bytes())
                if header.get("format_version") != 1 or header.get("id") != path.parent.name:
                    continue
                header["revisions"] = sorted(file.stem for file in (path.parent / "revisions").glob("*.json")
                                             if re.fullmatch(r"[a-f0-9]{64}", file.stem))
                if header.get("current_revision") not in header["revisions"]:
                    continue
                result.append(header)
            except (ValueError, OSError):
                continue
        return result

    def asset_path(self, scope, identity, relative):
        if scope == "draft":
            draft = self.get_draft(identity)
            allowed = {"accepted/" + item["path"] for item in draft["files"]}
            for batch_id in draft["batches"]:
                batch = self.get_batch(identity, batch_id)
                if batch["status"] == "complete":
                    for frame in batch["frames"]:
                        allowed.update((frame["source"], frame["thumbnail"]))
            root = self._draft_root(identity)
        elif scope == "preset":
            path = self.store.path(identity, relative)
            if path.suffix != ".png":
                raise ValueError("Unknown image asset")
            root = self.root / "presets" / identifier(identity)
            for revision_path in (root / "revisions").glob("*.json"):
                if not re.fullmatch(r"[a-f0-9]{64}", revision_path.stem):
                    continue
                data = self.store.path(identity, f"revisions/{revision_path.stem}.json").read_bytes()
                if digest(data) != revision_path.stem:
                    continue
                manifest = json.loads(data)
                if manifest.get("format_version") != 1:
                    continue
                for reference in manifest["files"]:
                    if reference["path"] == relative:
                        if digest(path.read_bytes()) != reference["sha256"]:
                            raise ValueError("Missing or altered image asset")
                        return path
            raise ValueError("Unknown image asset")
        else:
            raise ValueError("Unknown asset scope")
        path = (root / relative).resolve()
        if relative not in allowed or path.suffix != ".png" or not path.is_relative_to(root):
            raise ValueError("Unknown image asset")
        return path
