"""Generate deterministic quadrant universes from a saved curated preset."""
from __future__ import annotations

import argparse
import copy
import hashlib
import json
import math
import os
from pathlib import Path
import random
import shutil
import sys
import tempfile
import time
import uuid

from PIL import Image, ImageDraw, ImageFont, __version__ as pillow_version, features
from collection_catalogue import ROLES as ALLOWED_TYPES, required_pools
from collection_metrics import peak_memory_bytes
from layout import SIZE_ORDER, generate_layout, iter_bodies, validate_config as validate_layout_config
from map_render import _font, render_map
from preset_store import PresetStore, digest, encode

ROOT = Path(__file__).resolve().parent
GENERATOR_VERSION = "curated-1"
ROLES = {"sun": "suns", "planet": "planets", "moon": "moons"}


def write_json(path: Path, value: object) -> None:
    path.write_bytes(encode(value))


def derived_seed(seed: int, *parts: object) -> int:
    return int.from_bytes(hashlib.sha256(encode([seed, *parts])).digest()[:8], "big")


def positive_int(value: object, name: str, maximum: int = 1_000_000) -> None:
    if type(value) is not int or not 1 <= value <= maximum:
        raise ValueError(f"{name} must be an integer between 1 and {maximum}.")


def texture_pixels(config: dict, diameter: int) -> int:
    largest = max(settings["sun_diameter_world"] for settings in config["size_sets"].values())
    return round(4096 * diameter / largest)


def validate_config(config: dict) -> None:
    if type(config["seed"]) is not int or not 0 <= config["seed"] < 2**63:
        raise ValueError("seed must be an integer in [0, 2^63).")
    positive_int(config["layout_count"], "layout_count", 20)
    if config.get("generation", {}).get("max_texture_px", 4096) != 4096:
        raise ValueError("Source and largest-sun texture resolution is fixed at 4096 pixels.")
    preview, universe = config["preview"], config["universe"]
    positive_int(preview["scale_divisor"], "preview.scale_divisor", 1000)
    positive_int(preview["chunk_size_world"], "preview.chunk_size_world")
    for name in ("draw_grid", "draw_orbits", "draw_system_bounds", "draw_clusters", "draw_quadrants"):
        if name in preview and type(preview[name]) is not bool:
            raise ValueError(f"preview.{name} must be true or false.")
    for name in ("width_world", "height_world", "placement_attempts"):
        positive_int(universe[name], f"universe.{name}")
    if universe["width_world"] * 9 != universe["height_world"] * 16:
        raise ValueError("Universe dimensions must have a 16:9 ratio.")
    if any(universe[name] % preview["scale_divisor"] for name in ("width_world", "height_world")):
        raise ValueError("World dimensions must be divisible by scale_divisor.")
    width = universe["width_world"] // preview["scale_divisor"]
    height = universe["height_world"] // preview["scale_divisor"]
    if width * height > 300_000_000:
        raise ValueError("Preview exceeds 300 million pixels; increase scale_divisor.")
    required_margin = math.ceil(max(140 * preview["scale_divisor"], 76 * universe["width_world"] / 1920))
    if universe.get("edge_margin_world", 0) < required_margin:
        raise ValueError(f"edge_margin_world must be at least {required_margin} for map titles.")
    if set(config["size_sets"]) != set(SIZE_ORDER):
        raise ValueError("size_sets must contain ultra_large, large, medium, and small.")
    for size, settings in config["size_sets"].items():
        for kind in ROLES:
            positive_int(settings[f"{kind}_diameter_world"], f"{size}.{kind}_diameter_world")
            pixels = texture_pixels(config, settings[f"{kind}_diameter_world"])
            if not 8 <= pixels <= 4096:
                raise ValueError(f"{size} {kind} texture diameter must be 8..4096 pixels; got {pixels}.")
    validate_layout_config(config)


def preflight(manifest: dict, preset_root: Path) -> dict:
    """Validate exact accepted pools and images before expensive layout/export work."""
    settings = manifest["settings"]
    references = {item["path"]: item["sha256"] for item in manifest["files"]}
    pools, identities = {}, set()
    for entry in manifest["entries"]:
        identity, role, size = entry["asset_id"], entry["role"], entry["size_category"]
        if identity in identities:
            raise ValueError(f"Duplicate accepted asset identity: {identity}")
        identities.add(identity)
        if role not in ALLOWED_TYPES or entry["type"] not in ALLOWED_TYPES[role] or size not in SIZE_ORDER:
            raise ValueError(f"Invalid role/type/size for accepted asset {identity}")
        diameter = settings["size_sets"][size][f"{role[:-1]}_diameter_world"]
        pixels = texture_pixels(settings, diameter)
        if entry["diameter_world"] != diameter or entry["dimensions"] != [pixels, pixels]:
            raise ValueError(f"Stale derivative {identity}; rebuild draft derivatives and save a new revision.")
        for field in ("sprite", "thumbnail", "source"):
            relative = entry[field]
            path = (preset_root / relative).resolve()
            if not path.is_relative_to(preset_root.resolve()) or relative not in references:
                raise ValueError(f"Unowned {field} reference for {identity}")
        path = preset_root / entry["sprite"]
        if entry["sha256"] != references[entry["sprite"]] or digest(path.read_bytes()) != entry["sha256"]:
            raise ValueError(f"Altered sprite: {identity}")
        with Image.open(path) as image:
            if image.format != "PNG" or image.size != (pixels, pixels):
                raise ValueError(f"Wrong sprite dimensions/format: {identity}")
            image.verify()
        pools.setdefault((role, size), []).append(entry)
    missing = []
    for role, size in required_pools(settings):
        if not pools.get((role, size)):
            missing.append(f"{role}/{size}")
    if missing:
        raise ValueError("Missing accepted collection pools: " + ", ".join(missing))
    for pool in pools.values():
        pool.sort(key=lambda entry: entry["asset_id"])
    return pools


def assign_appearances(layout: dict, pools: dict, seed: int) -> None:
    for system in layout["systems"]:
        for body in iter_bodies(system):
            pool = pools[(ROLES[body["kind"]], body["size_set"])]
            rng = random.Random(derived_seed(seed, "appearance", body["id"]))
            entry = pool[rng.randrange(len(pool))]
            if body["kind"] != "sun":
                light = entry["recipe"].get("light_origin", [1.0, 0.5])
                captured_light_angle = math.degrees(math.atan2(light[1] - 0.5, light[0] - 0.5))
                body["rotation_degrees"] = round((body["rotation_degrees"] - captured_light_angle) % 360, 6)
            body.update({"sprite_id": entry["asset_id"], "asset_id": entry["asset_id"],
                         "sprite_name": entry["display_name"], "type": entry["type"],
                         "source_id": entry["source_id"], "asset_sha256": entry["sha256"],
                         "frame_number": entry["recipe"]["frame_number"], "phase": entry["recipe"]["phase"]})


def image_dependencies() -> dict:
    fonts = []
    for bold in (False, True):
        font = _font(14, bold)
        path = getattr(font, "path", None)
        fonts.append({"bold": bold, "sha256": digest(Path(path).read_bytes()) if path and Path(path).is_file() else "Pillow-embedded-default"})
    return {"python": sys.version.split()[0], "pillow": pillow_version,
            "freetype": features.version_module("freetype2"), "zlib": features.version_codec("zlib"), "fonts": fonts}


def implementation_version() -> str:
    hashes = {}
    for name in ("generate.py", "layout.py", "map_render.py", "collection_catalogue.py"):
        hashes[name] = digest((ROOT / name).read_bytes())
    return GENERATOR_VERSION + "-" + digest(encode(hashes))[:16]


def contact_sheet(entries: list[dict], preset_root: Path, destination: Path,
                  title: str = "Accepted collection / PixelPlanets (Deep-Fold, MIT)") -> None:
    columns, cell_width, cell_height = 6, 220, 150
    rows = max(1, math.ceil(len(entries) / columns))
    image = Image.new("RGB", (columns * cell_width, 60 + rows * cell_height), "#0c1421")
    draw, font = ImageDraw.Draw(image), ImageFont.load_default(size=13)
    draw.text((16, 18), title, font=font, fill="#eef4ff")
    for index, entry in enumerate(entries):
        x, y = index % columns * cell_width, 60 + index // columns * cell_height
        with Image.open(preset_root / entry["thumbnail"]) as source:
            sprite = source.convert("RGBA")
            sprite.thumbnail((100, 100), Image.Resampling.LANCZOS)
            image.paste(sprite, (x + (cell_width - sprite.width) // 2, y), sprite)
            sprite.close()
        draw.text((x + 8, y + 105), entry["display_name"], font=font, fill="#bbc9db")
        draw.text((x + 8, y + 124), f"{entry['role']} / {entry['size_category']}", font=font, fill="#8fa2b8")
    image.save(destination)
    image.close()


def overview(images: list[Path], destination: Path, config: dict) -> None:
    columns, cell_width, cell_height = 2, 960, 560
    rows = max(1, math.ceil(len(images) / columns))
    canvas = Image.new("RGB", (columns * cell_width, rows * cell_height + 50), "#0c1421")
    draw, font = ImageDraw.Draw(canvas), ImageFont.load_default(size=20)
    anchors = sum(config['size_sets'][size]['count'] for size in ('ultra_large', 'large'))
    cluster_label = "four quadrant clusters" if anchors == 4 else f"{anchors} quadrant cluster{'s' if anchors != 1 else ''}"
    if config.get('generation_settings'):
        cluster_label = config['generation_settings']['placement'].capitalize()
    draw.text((20, 14), f"Curated universe / seed {config['seed']} / {cluster_label}", font=font, fill="#edf3ff")
    for index, path in enumerate(images):
        x, y = index % columns * cell_width, 50 + index // columns * cell_height
        with Image.open(path) as source:
            source.thumbnail((cell_width - 12, cell_height - 30), Image.Resampling.LANCZOS)
            canvas.paste(source, (x + (cell_width - source.width) // 2, y))
        draw.text((x + 16, y + cell_height - 28), f"Layout {index + 1:02d}", font=font, fill="#bbc9db")
    canvas.save(destination)
    canvas.close()


def verified_export(destination: Path, inputs: dict) -> dict:
    manifest = json.loads((destination / "manifest.json").read_bytes())
    if (manifest.get("status") != "complete" or json.loads((destination / "inputs.json").read_bytes()) != inputs
            or any(manifest.get(key) != value for key, value in inputs.items())):
        raise ValueError("Existing export has different dependencies or incomplete content; remove it explicitly before regenerating.")
    expected = {"inputs.json", "overview.png", "collection_catalogue.png"}
    for index in range(inputs["layout_count"]):
        for name in ("layout.json", "map.png", "screen.png"):
            expected.add(f"layouts/layout_{index + 1:02d}/{name}")
    if set(manifest["outputs"]) != expected:
        raise ValueError("Existing export has an incomplete output manifest.")
    for relative, expected in manifest["outputs"].items():
        path = (destination / relative).resolve()
        if not path.is_relative_to(destination.resolve()) or not path.is_file() or digest(path.read_bytes()) != expected:
            raise ValueError(f"Missing or altered export: {relative}")
    return manifest


def generate_universe(root: Path, preset_id: str, revision: str | None, seed: int, progress=None) -> dict:
    root = Path(root).resolve()
    report = progress or (lambda message: None)
    store = PresetStore(root / "presets")
    if revision is None:
        revision = json.loads(store.path(preset_id, "preset.json").read_bytes())["current_revision"]
    manifest = store.load(preset_id, revision)
    config = copy.deepcopy(manifest["settings"])
    config["seed"] = seed
    validate_config(config)
    preset_root = root / "presets" / preset_id
    report("Checking accepted collection coverage and image integrity")
    pools = preflight(manifest, preset_root)
    version = implementation_version()
    inputs = {"preset_id": preset_id, "revision": revision, "preset_content_sha256": digest(encode(manifest)),
              "seed": seed, "layout_count": config["layout_count"],
              "generator_version": version, "dependencies": image_dependencies(),
              "asset_checksums": {entry["asset_id"]: entry["sha256"] for entry in manifest["entries"]}}
    destination = root / "exports" / preset_id / revision / version / f"seed_{seed}"
    relative = destination.relative_to(root).as_posix()
    if destination.exists():
        result = verified_export(destination, inputs)
        report("Reused verified completed export")
        return {"export_relative_path": relative, "manifest": result}
    destination.parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix=".staging-", dir=destination.parent))
    diagnostics = root / "diagnostics" / "universe_jobs" / uuid.uuid4().hex
    diagnostics.mkdir(parents=True)
    started = time.monotonic()
    timings = {"gpu_captures": 0, "placement_restarts": [],
               "initial_process_peak_working_set_bytes": peak_memory_bytes()}
    try:
        write_json(staging / "inputs.json", inputs)
        requests = [{"id": entry["asset_id"], "path": entry["sprite"], "sprite_name": entry["display_name"],
                     "type": entry["type"], "kind": entry["role"][:-1], "size_set": entry["size_category"]}
                    for entry in manifest["entries"]]
        screens, layout_seeds = [], []
        layout_seconds, map_seconds = 0.0, 0.0
        for index in range(config["layout_count"]):
            report(f"Placing layout {index + 1}/{config['layout_count']}")
            stage_start = time.monotonic()
            layout_seed = derived_seed(seed, "layout", index)
            layout = generate_layout(config, layout_seed)
            timings["placement_restarts"].append(layout["placement_restarts"])
            assign_appearances(layout, pools, layout_seed)
            layout_seeds.append(layout_seed)
            layout_seconds += time.monotonic() - stage_start
            folder = staging / "layouts" / f"layout_{index + 1:02d}"
            folder.mkdir(parents=True)
            write_json(folder / "layout.json", layout)
            report(f"Rendering maps {index + 1}/{config['layout_count']}")
            stage_start = time.monotonic()
            render_map(layout, requests, preset_root, config, folder / "map.png")
            render_map(layout, requests, preset_root, config, folder / "screen.png", target_width=1920)
            map_seconds += time.monotonic() - stage_start
            screens.append(folder / "screen.png")
        contact_sheet(manifest["entries"], preset_root, staging / "collection_catalogue.png")
        overview(screens, staging / "overview.png", config)
        result = {**inputs, "status": "complete", "layout_seeds": layout_seeds,
                  "outputs": {path.relative_to(staging).as_posix(): digest(path.read_bytes())
                              for path in sorted(staging.rglob("*")) if path.is_file()}}
        write_json(staging / "manifest.json", result)
        try:
            os.rename(staging, destination)
        except OSError:
            if not destination.exists():
                raise
            result = verified_export(destination, inputs)
        timings.update({"layout_seconds": layout_seconds, "map_seconds": map_seconds,
                        "total_seconds": time.monotonic() - started, "status": "complete"})
        report("Universe export complete")
        return {"export_relative_path": relative, "manifest": result}
    except Exception as error:
        timings.update({"status": "failed", "error": str(error), "total_seconds": time.monotonic() - started})
        raise
    finally:
        timings["process_peak_working_set_bytes"] = peak_memory_bytes()
        write_json(diagnostics / "timings.json", timings)
        if staging.exists() and staging.resolve().is_relative_to((root / "exports").resolve()):
            shutil.rmtree(staging)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--preset", help="Legacy format-one preset ID")
    parser.add_argument("--revision", help="Saved revision; defaults to the preset's current revision")
    parser.add_argument("--collection", help="Orb preset collection ID")
    parser.add_argument("--collection-revision")
    parser.add_argument("--universe", help="Universe generation preset ID")
    parser.add_argument("--universe-revision")
    parser.add_argument("--seed", type=int, required=True, help="Universe seed")
    parser.add_argument("--output-count", type=int, default=1, help="Independent consecutive-seed outputs (1..20)")
    args = parser.parse_args()
    if bool(args.preset) == bool(args.collection) or (args.collection and not args.universe):
        parser.error("Choose --collection with --universe, or --preset for a legacy export")
    if args.preset and args.output_count != 1:
        parser.error("Batch output count is supported by collection/universe generation only")
    try:
        if args.collection:
            from recipe_generate import generate_recipe_batch
            result = generate_recipe_batch(ROOT, args.collection, args.collection_revision,
                                           args.universe, args.universe_revision, args.seed,
                                           args.output_count, progress=print)
            for output in result['outputs']:
                print(ROOT / output['export_relative_path'] / 'overview.png')
        else:
            result = generate_universe(ROOT, args.preset, args.revision, args.seed, print)
            print(ROOT / result["export_relative_path"] / "overview.png")
        return 0
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Generation failed: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
