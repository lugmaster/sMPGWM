"""Generate PixelPlanets sprites and assemble reproducible universe previews."""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import hashlib
import json
import math
import os
from pathlib import Path
import random
import re
import shutil
import subprocess
import sys
import time
import traceback

sys.dont_write_bytecode = True

from PIL import Image, ImageDraw, ImageFont

from layout import SIZE_ORDER, generate_layout
from map_render import render_map

ROOT = Path(__file__).resolve().parent
SCENES = {
    "terran_wet": "Rivers/Rivers",
    "terran_dry": "DryTerran/DryTerran",
    "islands": "LandMasses/LandMasses",
    "no_atmosphere": "NoAtmosphere/NoAtmosphere",
    "gas_giant_1": "GasPlanet/GasPlanet",
    "gas_giant_2": "GasPlanetLayers/GasPlanetLayers",
    "ice": "IceWorld/IceWorld",
    "lava": "LavaWorld/LavaWorld",
    "star": "Star/Star",
    "asteroid": "Asteroids/Asteroid",
    "moon": "NoAtmosphere/NoAtmosphere",
}


def write_json(path: Path, value: object) -> None:
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def derived_seed(seed: int, *parts: object) -> int:
    text = json.dumps([seed, *parts], separators=(",", ":"))
    return int.from_bytes(hashlib.sha256(text.encode()).digest()[:4], "big")


def positive_int(value: object, name: str, maximum: int = 1_000_000) -> None:
    if type(value) is not int or not 1 <= value <= maximum:
        raise ValueError(f"{name} must be an integer between 1 and {maximum}.")


def texture_pixels(config: dict, diameter: int) -> int:
    largest_sun = max(settings["sun_diameter_world"] for settings in config["size_sets"].values())
    return round(config["generation"]["max_texture_px"] * diameter / largest_sun)


def validate_config(config: dict) -> None:
    if type(config["seed"]) is not int or not 0 <= config["seed"] < 2**63:
        raise ValueError("seed must be an integer in [0, 2^63).")
    positive_int(config["layout_count"], "layout_count", 20)
    preview = config["preview"]
    positive_int(preview["scale_divisor"], "preview.scale_divisor", 1000)
    positive_int(preview["chunk_size_world"], "preview.chunk_size_world")
    for name in ("draw_grid", "draw_orbits", "draw_system_bounds"):
        if type(preview[name]) is not bool:
            raise ValueError(f"preview.{name} must be true or false.")
    for name in ("width_world", "height_world", "placement_attempts"):
        positive_int(config["universe"][name], f"universe.{name}")
    if config["universe"]["width_world"] * 9 != config["universe"]["height_world"] * 16:
        raise ValueError("Universe width_world and height_world must have a 16:9 ratio.")
    if any(config["universe"][name] % preview["scale_divisor"] for name in ("width_world", "height_world")):
        raise ValueError("World dimensions must be divisible by scale_divisor to preserve the exact 16:9 image ratio.")
    gap = config["universe"]["minimum_system_gap_world"]
    if type(gap) is not int or gap < 0:
        raise ValueError("minimum_system_gap_world must be a nonnegative integer.")
    width = math.ceil(config["universe"]["width_world"] / preview["scale_divisor"])
    height = math.ceil(config["universe"]["height_world"] / preview["scale_divisor"])
    if width * height > 300_000_000:
        raise ValueError("Preview exceeds 300 million pixels. Increase scale_divisor or reduce map size.")
    required_margin = math.ceil(max(140 * preview["scale_divisor"], 76 * config["universe"]["width_world"] / 1920))
    if config["universe"].get("edge_margin_world", 0) < required_margin:
        raise ValueError(f"edge_margin_world must be at least {required_margin} so screen titles cannot cover systems.")
    for name in ("variants_per_preset", "sun_variants", "moon_variants"):
        positive_int(config["generation"][name], f"generation.{name}", 999)
    positive_int(config["generation"]["timeout_seconds"], "generation.timeout_seconds", 3600)
    positive_int(config["generation"]["max_texture_px"], "generation.max_texture_px", 4096)
    types = config["planet_types"]
    if not types or len(types) != len(set(types)) or any(t not in SCENES or t in ("sun", "moon") for t in types):
        raise ValueError("planet_types must contain distinct supported planet type IDs.")
    allowed_planets = set(SCENES) - {"moon", "asteroid", "star", "gas_giant_1"}
    for kind, allowed in (("planet", allowed_planets), ("moon", allowed_planets | {"asteroid"}), ("sun", {"star", "gas_giant_1"})):
        values = config[f"{kind}_types"]
        if not values or len(values) != len(set(values)) or not set(values) <= allowed:
            raise ValueError(f"Invalid {kind}_types.")
        for value in values:
            schemas = config["color_schemas"][value]
            if len(schemas) != 3 or not schemas[0] or any(len(s) != len(schemas[0]) for s in schemas):
                raise ValueError("Each type needs three equal-length color schemas.")
            for schema in schemas:
                if any(not isinstance(c, str) or not re.fullmatch(r"#[0-9a-fA-F]{6}", c) for c in schema):
                    raise ValueError("Color schemas require hex colors.")
    if type(config["generation"]["dither"]) is not bool:
        raise ValueError("dither must be boolean.")
    if set(config["size_sets"]) != set(SIZE_ORDER):
        raise ValueError("size_sets must contain ultra_large, large, medium, and small.")
    for size, settings in config["size_sets"].items():
        for name in ("count", "system_radius_world", "sun_diameter_world", "planet_diameter_world", "moon_diameter_world"):
            positive_int(settings[name], f"size_sets.{size}.{name}")
        for name in ("center_radius_world", "planet_count", "moon_count"):
            pair = settings[name]
            if not isinstance(pair, list) or len(pair) != 2 or any(type(v) is not int or v < 0 for v in pair) or pair[0] > pair[1]:
                raise ValueError(f"size_sets.{size}.{name} needs an ordered pair of nonnegative integers.")
        for kind in ("sun", "planet", "moon"):
            px = texture_pixels(config, settings[f"{kind}_diameter_world"])
            if not 8 <= px <= 4096:
                raise ValueError(f"{size} {kind} texture diameter must be 8..4096 pixels; got {px}.")


def make_requests(config: dict) -> list[dict]:
    requests = []
    for size in SIZE_ORDER:
        settings = config["size_sets"][size]
        for kind, planet_type in [(kind, t) for kind in ("planet", "sun", "moon") for t in config[f"{kind}_types"]]:
            count_key = f"{kind}_variants" if kind != "planet" else "variants_per_preset"
            count = 3 if planet_type in ("asteroid", "star", "gas_giant_1") else config["generation"][count_key]
            rng = random.Random(derived_seed(config["seed"], "sprites", size, planet_type))
            # Upstream reduces seeds modulo 1000; choose distinct nonzero residues.
            seeds = rng.sample(range(1, 1000), count)
            diameter = settings[f"{kind}_diameter_world"]
            for variant, seed in enumerate(seeds):
                phase = round(rng.random(), 8)
                rotation = round(rng.uniform(0, math.tau), 8)
                for schema_index, colors in enumerate(config["color_schemas"][planet_type]):
                    requests.append({
                        "id": f"{size}_{kind}_{planet_type}_{variant:02d}_{schema_index}",
                        "sprite_name": f"{planet_type}_{schema_index + 1}_{variant + 1:02d}",
                        "color_schema": schema_index, "colors": colors, "dither": config["generation"]["dither"],
                        "kind": kind, "type": planet_type, "size_set": size, "variant": variant,
                        "diameter_world": diameter,
                        "render_px": texture_pixels(config, diameter),
                        "seed": seed, "phase": phase,
                        "rotation_radians": rotation,
                        "scene": f"res://Planets/{SCENES[planet_type]}.tscn",
                    })
    return requests


def fingerprint_source(source: Path) -> dict[str, str]:
    paths = sorted((source / "Planets").rglob("*"))
    paths += [source / "LICENSE", source / "project.godot", source / "README.md"]
    result = {}
    for path in paths:
        if path.is_file():
            result[path.relative_to(source).as_posix()] = hashlib.sha256(path.read_bytes()).hexdigest()
    return result


def local_environment(run_dir: Path) -> dict[str, str]:
    env = os.environ.copy()
    for name in ("APPDATA", "LOCALAPPDATA", "TEMP", "TMP"):
        folder = run_dir / "runtime" / name
        folder.mkdir(parents=True, exist_ok=True)
        env[name] = str(folder)
    return env


def execute(command: list[str], cwd: Path, logfile: Path, timeout: int, env: dict) -> None:
    startup = None
    flags = 0
    if os.name == "nt":
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        flags = subprocess.CREATE_NO_WINDOW
    with logfile.open("w", encoding="utf-8") as output:
        result = subprocess.run(command, cwd=cwd, env=env, stdout=output, stderr=subprocess.STDOUT,
                                timeout=timeout, startupinfo=startup, creationflags=flags, check=False)
    if result.returncode:
        tail = logfile.read_text(encoding="utf-8", errors="replace")[-5000:]
        raise RuntimeError(f"Godot exited with code {result.returncode}. See {logfile}\n{tail}")
    log = logfile.read_text(encoding="utf-8", errors="replace")
    if "SCRIPT ERROR:" in log or "SHADER ERROR:" in log:
        raise RuntimeError(f"Godot reported script/shader errors. See {logfile}")


def render_sprites(config: dict, run_dir: Path, requests: list[dict]) -> dict:
    source = Path(config["source_project"]).expanduser().resolve()
    engine = Path(config["godot_executable"]).expanduser().resolve()
    if not (source / "Planets/Planet.gd").is_file() or not (source / "LICENSE").is_file():
        raise ValueError(f"Expected PixelPlanets source and LICENSE at {source}")
    if not engine.is_file():
        raise ValueError(f"Set godot_executable to your Godot 4 executable; not found: {engine}")
    if source == ROOT or ROOT in source.parents:
        raise ValueError("source_project must point to the original external PixelPlanets folder.")
    original = fingerprint_source(source)
    write_json(run_dir / "upstream_files.json", original)
    renderer = run_dir / "renderer"
    renderer.mkdir()
    shutil.copytree(source / "Planets", renderer / "Planets")
    shutil.copy2(source / "LICENSE", renderer / "LICENSE.PixelPlanets")
    for filename in ("project.godot", "render_sprites.gd"):
        shutil.copy2(ROOT / "godot_adapter" / filename, renderer / filename)
    copied = {}
    for relative, digest in original.items():
        if relative.startswith("Planets/"):
            copied[relative] = hashlib.sha256((renderer / relative).read_bytes()).hexdigest()
            if copied[relative] != digest:
                raise RuntimeError(f"Source copy differs: {relative}")
    env = local_environment(run_dir)
    engine_version = subprocess.check_output([str(engine), "--version"], env=env, text=True).strip()
    help_text = subprocess.check_output([str(engine), "--help"], env=env, text=True, encoding="utf-8", errors="replace")
    (run_dir / "godot_help.txt").write_text(help_text, encoding="utf-8")
    sprites_dir = run_dir / "sprites"
    sprites_dir.mkdir()
    command = [str(engine), "--path", str(renderer), "--audio-driver", "Dummy",
               "--rendering-method", config["generation"]["rendering_method"],
               "--rendering-driver", config["generation"]["rendering_driver"],
               "--resolution", "64x64", "--position", "-32000,-32000", "--disable-vsync",
               "--log-file", str(run_dir / "godot_engine.log"),
               "--script", "res://render_sprites.gd", "--",
               str(run_dir / "sprite_requests.json"), str(sprites_dir)]
    write_json(run_dir / "generation_command.json", {
        "argv": command, "cwd": str(renderer), "engine_version": engine_version,
        "mode": "unattended_offscreen_gpu",
        "reason": "Godot Windows headless display driver has only dummy rendering; shader capture needs a real GPU renderer."
    })
    try:
        execute(command, renderer, run_dir / "sprite_generation.log", config["generation"]["timeout_seconds"], env)
        sprite_hashes = {}
        for request in requests:
            path = sprites_dir / (request["id"] + ".png")
            if not path.is_file():
                raise RuntimeError(f"Missing generated sprite: {path.name}")
            with Image.open(path) as image:
                if image.size != (request["render_px"], request["render_px"]):
                    raise RuntimeError(f"Wrong sprite dimensions: {path.name}: {image.size}")
                rgba = image.convert("RGBA")
                if rgba.getchannel("A").getextrema()[1] == 0:
                    raise RuntimeError(f"Empty shader output: {path.name}")
                if all(low == high for low, high in rgba.getextrema()):
                    raise RuntimeError(f"Uniform shader output: {path.name}")
            sprite_hashes[path.name] = hashlib.sha256(path.read_bytes()).hexdigest()
        write_json(run_dir / "sprite_hashes.json", sprite_hashes)
    finally:
        if fingerprint_source(source) != original:
            raise RuntimeError("Original PixelPlanets files changed during this run. No changes were made there by this pipeline.")
        for relative, digest in copied.items():
            if hashlib.sha256((renderer / relative).read_bytes()).hexdigest() != digest:
                raise RuntimeError(f"Copied upstream file was unexpectedly modified: {relative}")
    return {"engine_version": engine_version, "mode": "unattended_offscreen_gpu", "upstream_unchanged": True}


def contact_sheet(requests: list[dict], sprites_dir: Path, destination: Path) -> None:
    groups = {}
    for request in requests:
        groups.setdefault((request["size_set"], request["kind"] + ": " + request["type"] + " palette " + str(request["color_schema"] + 1)), []).append(request)
    cell_width, cell_height, left, top = 190, 110, 250, 65
    columns = max(len(group) for group in groups.values())
    image = Image.new("RGB", (left + columns * cell_width + 20, top + len(groups) * cell_height), "#0c1421")
    draw = ImageDraw.Draw(image)
    font = ImageFont.load_default(size=14)
    draw.text((18, 16), "PixelPlanets / Deep-Fold - generated static catalogue", fill="#ebeff7", font=font)
    for row, ((size, kind), group) in enumerate(groups.items()):
        y = top + row * cell_height
        draw.text((12, y + 30), f"{size}\n{kind}", fill="#bbc9db", font=font)
        for column, request in enumerate(group):
            with Image.open(sprites_dir / (request["id"] + ".png")) as source:
                sprite = source.convert("RGBA")
                sprite.thumbnail((80, 80), Image.Resampling.LANCZOS)
                x = left + column * cell_width + (cell_width - sprite.width) // 2
                image.paste(sprite, (x, y), sprite)
            name = request["sprite_name"]
            x = left + column * cell_width + (cell_width - draw.textlength(name, font=font)) / 2
            draw.text((x, y + 81), name, fill="#8fa2b8", font=font)
    image.save(destination)


def overview(images: list[Path], destination: Path, config: dict) -> None:
    columns = 2
    rows = max(2, math.ceil((len(images) + 1) / columns))
    cell_width, cell_height = 960, 540
    canvas = Image.new("RGB", (columns * cell_width, rows * cell_height), "#0c1421")
    draw = ImageDraw.Draw(canvas)
    font = ImageFont.load_default(size=22)
    counts = " / ".join(f'{config["size_sets"][size]["count"]} {size.replace("_", " ")}' for size in SIZE_ORDER)
    for index, path in enumerate(images):
        x = index % columns * cell_width
        y = index // columns * cell_height
        with Image.open(path) as source:
            source.thumbnail((cell_width - 12, cell_height - 36), Image.Resampling.LANCZOS)
            canvas.paste(source, (x + (cell_width - source.width) // 2, y))
        draw.text((x + 16, y + cell_height - 30), path.name, fill="#cbd8e8", font=font)
    x = len(images) % columns * cell_width + 45
    y = len(images) // columns * cell_height + 150
    draw.text((x, y), f'UNIVERSE / seed {config["seed"]}', fill="#f2f5fb", font=font)
    draw.text((x, y + 42), counts, fill="#cbd8e8", font=font)
    draw.text((x, y + 84), "Open *_screen.png for a 16:9 screen view.", fill="#9bafc7", font=font)
    draw.text((x, y + 120), "Open universe_*.png for full 1:10 detail.", fill="#9bafc7", font=font)
    canvas.save(destination)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", default="config.json", help="JSON path inside tools/universe_poc (default: config.json)")
    parser.add_argument("--seed", type=int, help="Override the configured universe seed")
    parser.add_argument("--layouts", type=int, help="Override the number of layout previews")
    parser.add_argument("--no-open", action="store_true", help="Do not open the overview in the default image viewer")
    args = parser.parse_args()
    config_path = Path(args.config)
    config_path = (ROOT / config_path).resolve() if not config_path.is_absolute() else config_path.resolve()
    if not config_path.is_relative_to(ROOT):
        parser.error("Config must be inside tools/universe_poc.")
    try:
        raw_config = config_path.read_bytes()
        config = json.loads(raw_config.decode("utf-8-sig"))
        if args.seed is not None:
            config["seed"] = args.seed
        if args.layouts is not None:
            config["layout_count"] = args.layouts
        validate_config(config)
    except (OSError, ValueError, KeyError, TypeError) as error:
        parser.error(str(error))
    stamp = datetime.now(timezone.utc).strftime("%Y%m%d_%H%M%S_%fZ")
    run_dir = ROOT / "runs" / f"{stamp}_seed_{config['seed']}"
    run_dir.mkdir(parents=True)
    (run_dir / "input_config.json").write_bytes(raw_config)
    write_json(run_dir / "resolved_config.json", config)
    manifest = {"status": "running", "started_utc": stamp, "config_path": str(config_path),
                "argv": sys.argv, "python_version": sys.version, "outputs": [],
                "scale_note": "World coordinates and diameters are divided by scale_divisor for preview rendering. Diameters include full sprite footprint (sun flares / rings)."}
    write_json(run_dir / "run.json", manifest)
    start = time.monotonic()

    def log(message: str) -> None:
        line = f"[{time.monotonic() - start:7.2f}s] {message}"
        print(line, flush=True)
        with (run_dir / "run.log").open("a", encoding="utf-8") as output:
            output.write(line + "\n")

    log(f"Iteration: {run_dir}")
    try:
        # Validate placement before spending GPU time on the catalogue.
        layouts = []
        for index in range(config["layout_count"]):
            seed = derived_seed(config["seed"], "layout", index)
            layout = generate_layout(config, seed)
            layouts.append(layout)
            write_json(run_dir / f"layout_{index + 1:02d}.json", layout)
        requests = make_requests(config)
        write_json(run_dir / "sprite_requests.json", requests)
        manifest["sprite_count"] = len(requests)
        manifest["layout_seeds"] = [layout["seed"] for layout in layouts]
        manifest["implementation_hashes"] = {str(path.relative_to(ROOT)): hashlib.sha256(path.read_bytes()).hexdigest()
                                            for path in sorted(ROOT.glob("*.py"))}
        write_json(run_dir / "run.json", manifest)
        log(f"Generating {len(requests)} static sprites from seeded inputs using the unchanged PixelPlanets scenes.")
        manifest.update(render_sprites(config, run_dir, requests))
        log("Sprite generation and upstream integrity checks passed.")
        contact_sheet(requests, run_dir / "sprites", run_dir / "sprite_catalogue.png")
        images = []
        screen_images = []
        for index, layout in enumerate(layouts):
            path = run_dir / f"universe_{index + 1:02d}.png"
            render_map(layout, requests, run_dir / "sprites", config, path)
            images.append(path)
            screen_path = run_dir / f"universe_{index + 1:02d}_screen.png"
            render_map(layout, requests, run_dir / "sprites", config, screen_path, target_width=1920)
            screen_images.append(screen_path)
            log(f"Rendered {path.name}: {layout['system_count']} systems / {layout['body_count']} bodies.")
        overview(screen_images, run_dir / "overview.png", config)
        manifest["status"] = "complete"
        manifest["outputs"] = [p.name for p in images + screen_images] + ["overview.png", "sprite_catalogue.png"]
        manifest["elapsed_seconds"] = round(time.monotonic() - start, 3)
        write_json(run_dir / "run.json", manifest)
        (ROOT / "runs" / "latest.txt").write_text(str(run_dir) + "\n", encoding="utf-8")
        log(f"Complete. View {run_dir / 'overview.png'}")
        if config.get("open_result", True) and not args.no_open and os.name == "nt":
            try:
                os.startfile(run_dir / "overview.png")
            except OSError as error:
                log(f"Could not launch the image viewer; open overview.png manually: {error}")
        return 0
    except Exception as error:
        manifest["status"] = "failed"
        manifest["error"] = str(error)
        manifest["elapsed_seconds"] = round(time.monotonic() - start, 3)
        write_json(run_dir / "run.json", manifest)
        (run_dir / "error.log").write_text(traceback.format_exc(), encoding="utf-8")
        log(f"FAILED: {error}")
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
