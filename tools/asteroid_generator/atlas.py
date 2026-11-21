"""Pack generated rotation frames into one transparent atlas and frame index."""

import json
from pathlib import Path, PureWindowsPath
import uuid

from PIL import Image

from batch_config import MAX_SEED, VARIANT_COUNTS, atlas_layout, validate_config
from material_presets import validate_snapshot


ALL_VARIANTS = {
    "plain", "Ore1", "Ore2", "Ore3", "Ore4", "Ore5", "Ore6", "Ore7", "Ore8",
    "BlackCrystal", "BlueCrystal", "GreenCrystal", "OrangeCrystal",
    "PurpleCrystal", "RedCrystal", "WhiteCrystal", "YellowCrystal",
}


def _source_path(root, value):
    if type(value) is not str or not value or "\\" in value:
        raise ValueError("Manifest image paths must be relative paths with forward slashes.")
    path = Path(value)
    if path.is_absolute() or PureWindowsPath(value).drive or ".." in path.parts:
        raise ValueError("Manifest image path must remain inside its render directory.")
    resolved = (root / path).resolve()
    if not resolved.is_relative_to(root) or resolved.suffix.lower() != ".png":
        raise ValueError("Manifest image path must identify a PNG inside its render directory.")
    if not resolved.is_file():
        raise ValueError(f"Generated image is missing: {value}")
    return resolved


def assemble_atlas(manifest_path, output_dir, config):
    config = validate_config(config)
    manifest_path = Path(manifest_path).resolve()
    root = manifest_path.parent
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    if type(manifest) is not dict or type(manifest.get("schema_version")) is not int or manifest["schema_version"] != 1:
        raise ValueError("Unsupported render manifest.")
    preset = manifest.get('material_preset')
    if preset is not None:
        preset = validate_snapshot(preset)
        if (preset['id'] != config['material_preset_id']
                or preset['revision'] != config['material_preset_revision']):
            raise ValueError('Material preset snapshot does not match the batch settings.')
    elif config['material_preset_id'] != 'default':
        raise ValueError('Material preset snapshot is missing from the render manifest.')
    for key, expected in (("frame_size", config["resolution"]), ("frame_count", config["frame_count"])):
        if type(manifest.get(key)) is not int or manifest[key] != expected:
            raise ValueError(f"Render manifest {key} does not match the batch settings.")
    items = manifest.get("items")
    count = config["asteroid_count"] * VARIANT_COUNTS[config["variants"]]
    if type(items) is not list or len(items) != count:
        raise ValueError(f"Expected {count} generated sequences.")
    expected_variants = {
        "all": ALL_VARIANTS, "pair": {"with_props", "without_props"}, "plain": {"plain"},
    }[config["variants"]]
    observed = set()
    sources = []
    asteroid_seeds = {}
    for item in items:
        if type(item) is not dict:
            raise ValueError("Each render manifest item must be an object.")
        index = item.get("asteroid_index")
        variant = item.get("variant")
        if type(index) is not int or not 0 <= index < config["asteroid_count"]:
            raise ValueError("Manifest asteroid index is outside the batch.")
        if type(variant) is not str or variant not in expected_variants:
            raise ValueError("Manifest variant does not match the selected export mode.")
        identity = (index, variant)
        if identity in observed:
            raise ValueError("Duplicate asteroid variant in render manifest.")
        observed.add(identity)
        seeds = []
        for name in ("style_seed", "shape_seed", "spin_seed"):
            value = item.get(name)
            if type(value) is not int or not 0 <= value <= MAX_SEED:
                raise ValueError("Manifest seeds must be resolved nonnegative integers.")
            seeds.append(value)
        if index in asteroid_seeds and asteroid_seeds[index] != seeds:
            raise ValueError("Variants of one asteroid must share seeds.")
        asteroid_seeds[index] = seeds
        sources.append(_source_path(root, item.get("spritesheet")))
    layout = atlas_layout(config, len(items))
    size = config["resolution"]
    output_dir = Path(output_dir)
    output_dir.mkdir(parents=True, exist_ok=True)
    temporary_id = uuid.uuid4().hex
    png_temp = output_dir / f".atlas-{temporary_id}.png"
    json_temp = output_dir / f".atlas-{temporary_id}.json"
    atlas = Image.new("RGBA", (layout["width"], layout["height"]), (0, 0, 0, 0))
    frames = []
    try:
        for item, source in zip(items, sources):
            with Image.open(source) as sheet:
                if sheet.size != (size * config["frame_count"], size) or getattr(sheet, "n_frames", 1) != 1:
                    raise ValueError(f"Unexpected spritesheet dimensions or animation: {source.name}")
                sheet = sheet.convert("RGBA")
                for frame_index in range(config["frame_count"]):
                    slot = len(frames)
                    x = (slot % layout["columns"]) * size
                    y = (slot // layout["columns"]) * size
                    tile = sheet.crop((frame_index * size, 0, (frame_index + 1) * size, size))
                    atlas.paste(tile, (x, y))
                    frames.append({
                        "asteroid_index": item["asteroid_index"], "variant": item["variant"],
                        "frame_index": frame_index, "x": x, "y": y, "width": size, "height": size,
                        "style_seed": item["style_seed"], "shape_seed": item["shape_seed"],
                        "spin_seed": item["spin_seed"],
                    })
        metadata = {
            "schema_version": 1, "image": "atlas.png", **layout,
            "frame_size": size, "variant_count": len(items), "settings": config, "frames": frames,
        }
        if preset is not None:
            metadata['material_preset'] = preset
        atlas.save(png_temp, format="PNG")
        json_temp.write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
        png_temp.replace(output_dir / "atlas.png")
        json_temp.replace(output_dir / "atlas.json")
    finally:
        atlas.close()
        png_temp.unlink(missing_ok=True)
        json_temp.unlink(missing_ok=True)
    return {**layout, "frame_size": size, "variant_count": len(items)}
