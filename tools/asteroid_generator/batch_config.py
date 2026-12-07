"""Validated local batch settings and reproducible per-asteroid seeds."""

import hashlib
import math
import secrets
import re

from appearance_settings import APPEARANCE_PRESETS, validate_appearance_settings


DEFAULTS = {
    "generate_compounds": True,
    "compound_overlap": 0.25,
    "compound_seam_blur": 3.0,
    "compound_seam_width": 4.0,
    "compound_seed": None,
    "compound_columns": 0,
    "asteroid_count": 1,
    "frame_count": 8,
    "resolution": 64,
    "margin": 2,
    "style_seed": 12346,
    "shape_seed": 23456,
    "spin_seed": 34567,
    "variants": "all",
    "template": "realistic",
    "appearance_settings": dict(APPEARANCE_PRESETS['realistic']),
    "prop_count_min": 8,
    "prop_count_max": 16,
    "prop_scale_min": 0.8,
    "prop_scale_max": 1.2,
    "rotation": "free",
    "atlas_columns": 0,
    "material_preset_id": "default",
    "material_preset_revision": 0,
}

VARIANT_COUNTS = {"all": 17, "pair": 2, "plain": 1}
TEMPLATES = tuple(APPEARANCE_PRESETS)
MAX_FRAMES = 4096
MAX_ATLAS_DIMENSION = 8192
MAX_ATLAS_PIXELS = 16_777_216
MAX_SEED = 2_147_483_647


def _integer(value, name, minimum, maximum):
    if type(value) is not int or not minimum <= value <= maximum:
        raise ValueError(f"{name} must be an integer from {minimum} to {maximum}.")


def frame_dimensions(config):
    resolution = config['resolution']
    if type(resolution) is int and resolution in (32, 64, 128, 256):
        return resolution, resolution
    if type(resolution) is str and resolution in ('64x128', '128x64'):
        width, height = resolution.split('x')
        return int(width), int(height)
    raise ValueError('resolution must be 32, 64, 128, 256, 64x128, or 128x64.')


def variants_per_asteroid(config, material_count=16):
    if config['variants'] == 'all':
        return 1 + material_count
    return 2 if config['variants'] == 'pair' and material_count else 1


def atlas_layout(config, variant_count=None):
    """Return dimensions; variant_count is the total number of exported sequences."""
    if variant_count is None:
        variant_count = config["asteroid_count"] * VARIANT_COUNTS[config["variants"]]
    _integer(variant_count, "variant_count", 1, MAX_FRAMES)
    total = variant_count * config["frame_count"]
    if total > MAX_FRAMES:
        raise ValueError(f"Batch exceeds {MAX_FRAMES} frames; reduce asteroids or rotation frames.")
    columns = config["atlas_columns"] or math.ceil(math.sqrt(total))
    columns = min(columns, total)
    rows = (total + columns - 1) // columns
    frame_width, frame_height = frame_dimensions(config)
    width = columns * frame_width
    height = rows * frame_height
    if max(width, height) > MAX_ATLAS_DIMENSION:
        raise ValueError(f"Atlas exceeds {MAX_ATLAS_DIMENSION} pixels on one side; adjust columns or batch size.")
    if width * height > MAX_ATLAS_PIXELS:
        raise ValueError("Atlas exceeds 16 megapixels; reduce resolution or batch size.")
    return {
        "columns": columns, "rows": rows, "width": width, "height": height,
        "frame_count": total,
    }


def validate_config(payload, material_count=None):
    if type(payload) is not dict:
        raise ValueError("Settings must be a JSON object.")
    unknown = set(payload) - set(DEFAULTS)
    if unknown:
        raise ValueError("Unknown settings: " + ", ".join(sorted(str(key) for key in unknown)))
    config = {**DEFAULTS, **payload}
    if type(config['generate_compounds']) is not bool:
        raise ValueError('generate_compounds must be boolean.')
    for name, low, high in (('compound_overlap', .01, .5), ('compound_seam_blur', 0, 8), ('compound_seam_width', 1, 8)):
        value = config[name]
        if type(value) not in (int, float) or not math.isfinite(value) or not low <= value <= high:
            raise ValueError(f'{name} must be finite and between {low} and {high}.')
    _integer(config['compound_columns'], 'compound_columns', 0, 128)
    if config['compound_seed'] is not None:
        _integer(config['compound_seed'], 'compound_seed', 0, MAX_SEED)
    preset_id = config['material_preset_id']
    if type(preset_id) is not str or not re.fullmatch(r'default|[a-f0-9]{32}', preset_id):
        raise ValueError('Invalid material preset ID.')
    _integer(config['material_preset_revision'], 'material_preset_revision', 0, 1_000_000)
    for name, minimum, maximum in (
        ("asteroid_count", 1, 16), ("frame_count", 1, 64),
        ("margin", 0, 8), ("prop_count_min", 1, 64), ("prop_count_max", 1, 64),
        ("atlas_columns", 0, 128),
    ):
        _integer(config[name], name, minimum, maximum)
    if config['generate_compounds'] and config['frame_count'] < 3:
        raise ValueError('Compounds require at least three frames per asteroid; disable compounds for fewer frames.')
    frame_width, frame_height = frame_dimensions(config)
    if config["margin"] * 2 >= min(frame_width, frame_height):
        raise ValueError("margin must leave room inside the frame.")
    for name in ("style_seed", "shape_seed", "spin_seed"):
        if config[name] is not None:
            _integer(config[name], name, 0, MAX_SEED)
    for name, options in (
        ("variants", VARIANT_COUNTS), ("template", TEMPLATES), ("rotation", ("free", "z")),
    ):
        if type(config[name]) is not str or config[name] not in options:
            raise ValueError(f"Invalid {name}; choose one of: {', '.join(options)}.")
    config['appearance_settings'] = validate_appearance_settings(config['template'], payload.get('appearance_settings', {}))
    for name in ("prop_scale_min", "prop_scale_max"):
        value = config[name]
        if type(value) not in (int, float) or not 0.1 <= value <= 3 or not math.isfinite(value):
            raise ValueError(f"{name} must be a finite number from 0.1 to 3.")
        config[name] = float(value)
    if config["prop_count_min"] > config["prop_count_max"]:
        raise ValueError("Minimum attachment count cannot exceed maximum attachment count.")
    if config["prop_scale_min"] > config["prop_scale_max"]:
        raise ValueError("Minimum attachment scale cannot exceed maximum attachment scale.")
    if material_count is None:
        # Custom preset budgets are finalized once the saved snapshot is loaded.
        material_count = 16 if preset_id == 'default' else 0
    _integer(material_count, 'material_count', 0, 64)
    atlas_layout(config, config['asteroid_count'] * variants_per_asteroid(config, material_count))
    return config


def resolve_seeds(config, material_count=None):
    """Resolve blanks once; vary shapes while preserving style and spin across a batch."""
    effective = validate_config(config, material_count)
    if effective['compound_seed'] is None:
        effective['compound_seed'] = secrets.randbelow(MAX_SEED + 1)
    seeds = {}
    for kind in ("style", "shape", "spin"):
        name = kind + "_seed"
        if effective[name] is None:
            effective[name] = secrets.randbelow(MAX_SEED + 1)
        master = effective[name]
        values = [master]
        for index in range(1, effective["asteroid_count"]):
            value = master
            if kind == "shape":
                digest = hashlib.sha256(f"{master}:{kind}:{index}".encode("ascii")).digest()
                value = int.from_bytes(digest[:8], "big") % (MAX_SEED + 1)
                while value in values:
                    value = (value + 1) % (MAX_SEED + 1)
            values.append(value)
        seeds[kind] = values
    return effective, seeds
