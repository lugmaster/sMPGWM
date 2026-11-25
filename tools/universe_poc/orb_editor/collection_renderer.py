"""Serialized PixelPlanets capture support for previews and selected world tuples."""

import os
import json
from pathlib import Path
import shutil
import subprocess
import time

from PIL import Image
from .collection_metrics import peak_memory_bytes
from .preset_store import digest, encode

ROOT = Path(__file__).resolve().parent


def source_fingerprint(source):
    values = {}
    for path in sorted((source / "Planets").rglob("*")):
        if path.is_file():
            values[path.relative_to(source).as_posix()] = digest(path.read_bytes())
    values["LICENSE"] = digest((source / "LICENSE").read_bytes())
    return digest(encode(values))


def subprocess_options():
    if os.name != "nt":
        return {}
    startup = subprocess.STARTUPINFO()
    startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    startup.wShowWindow = subprocess.SW_HIDE
    return {"startupinfo": startup, "creationflags": subprocess.CREATE_NO_WINDOW}


def prepare(root, defaults):
    source = Path(defaults["source_project"]).resolve()
    engine = Path(defaults["godot_executable"]).resolve()
    if os.name == "nt":
        for suffix in ("_console.exe", ".console.exe"):
            if engine.name.endswith(suffix):
                native = engine.with_name(engine.name[:-len(suffix)] + ".exe")
                if native.is_file():
                    engine = native
                break
    if not engine.is_file() or not (source / "Planets/Planet.gd").is_file():
        raise ValueError("Set the PixelPlanets source_project and godot_executable in rendering.json before capturing candidates")
    upstream = source_fingerprint(source)
    adapter = digest(encode({name: digest((ROOT / "godot_adapter" / name).read_bytes())
                             for name in ("render_sprites.gd", "project.godot")}))
    version = subprocess.check_output([str(engine), "--version"], text=True, timeout=30, **subprocess_options()).strip()
    fingerprint = digest(encode([upstream, adapter, version]))
    destination = root / "workspace/renderer" / fingerprint
    if not (destination / "ready.json").is_file():
        destination.mkdir(parents=True, exist_ok=True)
        shutil.copytree(source / "Planets", destination / "Planets", dirs_exist_ok=True)
        shutil.copy2(source / "LICENSE", destination / "LICENSE.PixelPlanets")
        for name in ("render_sprites.gd", "project.godot"):
            shutil.copy2(ROOT / "godot_adapter" / name, destination / name)
        (destination / "ready.json").write_bytes(encode({"fingerprint": fingerprint}))
    return {"engine_version": version, "upstream_fingerprint": upstream,
            "adapter_fingerprint": adapter, "renderer_fingerprint": fingerprint}, destination, engine


def capture(root, defaults, batch_directory, recipe, job, cancel, frame_indices=None):
    indices = list(range(9)) if frame_indices is None else list(frame_indices)
    if not indices or len(indices) != len(set(indices)) or any(type(i) is not int or not 0 <= i < 9 for i in indices):
        raise ValueError("Requested frame indices must be unique integers in 0..8")
    indices.sort()
    started = time.monotonic()
    metadata, renderer, engine = prepare(root, defaults)
    recipe = {**recipe, **metadata}
    cache_key = digest(encode([recipe, indices, defaults.get("generation", {}).get("rendering_method", "gl_compatibility"),
                               defaults.get("generation", {}).get("rendering_driver", "opengl3")]))
    cache = root / "cache/derived_images/candidates" / cache_key
    diagnostics = root / "diagnostics/collection_jobs" / job["id"]
    diagnostics.mkdir(parents=True, exist_ok=True)
    if (cache / "complete.json").is_file():
        try:
            frames = json.loads((cache / "complete.json").read_bytes())
            if [frame['frame_number'] - 1 for frame in frames] != indices:
                raise ValueError("Incomplete cache")
            for frame in frames:
                prefix = f"frame_{frame['frame_number']:02d}"
                if digest((cache / prefix / "source.png").read_bytes()) != frame["sha256"]:
                    raise ValueError("Altered cached image")
                with Image.open(cache / prefix / "thumbnail.png") as image:
                    image.verify()
            for frame in frames:
                if cancel.is_set():
                    raise InterruptedError("Candidate capture cancelled")
                prefix = f"frame_{frame['frame_number']:02d}"
                shutil.copytree(cache / prefix, batch_directory / prefix, dirs_exist_ok=True)
            shutil.copy2(renderer / "LICENSE.PixelPlanets", batch_directory / "LICENSE.PixelPlanets")
            (diagnostics / "metrics.json").write_bytes(encode({"capture_count": 0, "cache_hit": True,
                                                               "seconds": time.monotonic() - started,
                                                               "authoring_process_peak_working_set_bytes": peak_memory_bytes()}))
            return recipe, frames
        except (OSError, ValueError, KeyError):
            pass
    requests = []
    for index in indices:
        requests.append({**recipe, "id": f"frame_{index + 1:02d}", "render_px": 4096,
                         "phase": index / 9, "frame_number": index + 1})
    request_path = batch_directory / "requests.json"
    request_path.write_bytes(encode(requests))
    output = batch_directory / "capture"
    output.mkdir()
    command = [str(engine), "--path", str(renderer), "--audio-driver", "Dummy",
               "--rendering-method", defaults.get("generation", {}).get("rendering_method", "gl_compatibility"),
               "--rendering-driver", defaults.get("generation", {}).get("rendering_driver", "opengl3"),
               "--resolution", "64x64", "--position", "-32000,-32000", "--disable-vsync",
               "--script", "res://render_sprites.gd", "--", str(request_path), str(output)]
    renderer_peak = 0
    with (diagnostics / "renderer.log").open("w", encoding="utf-8") as logfile:
        process = subprocess.Popen(command, cwd=renderer, stdout=logfile, stderr=subprocess.STDOUT,
                                   **subprocess_options())
        try:
            while process.poll() is None:
                renderer_peak = max(renderer_peak, peak_memory_bytes(process) or 0)
                job["completed"] = len(list(output.glob("frame_*.png")))
                if cancel.wait(0.2):
                    raise InterruptedError("Candidate capture cancelled")
                if time.monotonic() - started > defaults.get("generation", {}).get("timeout_seconds", 600):
                    raise TimeoutError("Candidate capture timed out; see diagnostics/collection_jobs")
            log = (diagnostics / "renderer.log").read_text(encoding="utf-8", errors="replace")
            if process.returncode or "SCRIPT ERROR:" in log or "SHADER ERROR:" in log:
                raise RuntimeError("Godot capture failed: " + log[-2500:])
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
    if cancel.is_set():
        raise InterruptedError("Candidate capture cancelled")
    frames = []
    for request in requests:
        frame = batch_directory / request["id"]
        frame.mkdir(exist_ok=True)
        source = output / (request["id"] + ".png")
        with Image.open(source) as image:
            if image.size != (4096, 4096) or image.mode != "RGBA":
                raise ValueError("Capture must be a transparent 4096 RGBA image")
            image.thumbnail((192, 192), Image.Resampling.LANCZOS)
            image.save(frame / "thumbnail.png")
        source.replace(frame / "source.png")
        frames.append({"frame_number": request["frame_number"], "phase": request["phase"],
                       "renderer_environment": [line for line in log.splitlines() if any(word in line for word in ("OpenGL", "Vulkan", "Adapter", "Driver", "GPU"))],
                       "sha256": digest((frame / "source.png").read_bytes())})
    shutil.copy2(renderer / "LICENSE.PixelPlanets", batch_directory / "LICENSE.PixelPlanets")
    if source_fingerprint(Path(defaults["source_project"]).resolve()) != metadata["upstream_fingerprint"]:
        raise ValueError("PixelPlanets source changed during capture; regenerate candidates")
    cache.mkdir(parents=True, exist_ok=True)
    for frame in frames:
        prefix = f"frame_{frame['frame_number']:02d}"
        shutil.copytree(batch_directory / prefix, cache / prefix, dirs_exist_ok=True)
    (cache / "complete.json").write_bytes(encode(frames))
    (diagnostics / "metrics.json").write_bytes(encode({"capture_count": len(indices), "cache_hit": False,
                                                       "seconds": time.monotonic() - started,
                                                       "renderer_peak_working_set_bytes": renderer_peak or None,
                                                       "authoring_process_peak_working_set_bytes": peak_memory_bytes()}))
    return recipe, frames
