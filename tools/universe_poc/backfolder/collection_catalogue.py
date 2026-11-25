"""PixelPlanets type catalogue and palette slots read from upstream scenes."""

from pathlib import Path
import re

SIZES = ("ultra_large", "large", "medium", "small")
BODY_ROLES = ("suns", "planets", "moons")
PLANETS = ("terran_wet", "terran_dry", "islands", "no_atmosphere", "gas_giant_1", "gas_giant_2", "ice", "lava")
# Format-one compatibility only; recipe presets choose roles independently of scenes.
ROLES = {"suns": ("gas_giant_1", "star"), "planets": PLANETS, "moons": (*PLANETS, "asteroid")}
SCENES = {"terran_wet": "Rivers/Rivers", "terran_dry": "DryTerran/DryTerran",
          "islands": "LandMasses/LandMasses", "no_atmosphere": "NoAtmosphere/NoAtmosphere",
          "gas_giant_1": "GasPlanet/GasPlanet", "gas_giant_2": "GasPlanetLayers/GasPlanetLayers",
          "ice": "IceWorld/IceWorld", "lava": "LavaWorld/LavaWorld", "star": "Star/Star",
          "asteroid": "Asteroids/Asteroid"}
NAMES = {"terran_wet": "Terran Wet", "terran_dry": "Terran Dry", "islands": "Islands",
         "no_atmosphere": "No Atmosphere", "gas_giant_1": "Gas Giant 1", "gas_giant_2": "Gas Giant 2",
         "ice": "Ice", "lava": "Lava", "star": "Star", "asteroid": "Asteroid"}


def read_types(source):
    result = []
    for identity, scene in SCENES.items():
        text = (Path(source) / "Planets" / (scene + ".tscn")).read_text(encoding="utf-8")
        materials = {}
        for material, body in re.findall(r'\[sub_resource type="ShaderMaterial" id="([^"]+)"\]([^\[]*)', text):
            fields = []
            for uniform, values in re.findall(r'shader_parameter/(colors|dark_colors) = PackedColorArray\(([^)]*)\)', body):
                numbers = [float(value.strip()) for value in values.split(",")]
                colors = []
                for offset in range(0, len(numbers), 4):
                    colors.append("#" + "".join(f"{round(component * 255):02x}" for component in numbers[offset:offset + 4]))
                fields.append((uniform, colors))
            materials[material] = fields
        colors, slots, groups, layers = [], [], [], []
        for node, attributes, body in re.findall(r'\[node name="([^"]+)"([^\]]*)\]([^\[]*)', text):
            if re.search(r'\bparent="\."', attributes):
                visible = re.search(r'^\s*visible\s*=\s*(true|false)\s*$', body, re.MULTILINE)
                layers.append({"id": node, "label": node,
                               "default_enabled": visible is None or visible[1] == "true"})
            match = re.search(r'material = SubResource\("([^"]+)"\)', body)
            if not match:
                continue
            for uniform, palette in materials[match[1]]:
                groups.append({"node": node, "uniform": uniform, "offset": len(colors), "count": len(palette)})
                for index, color in enumerate(palette):
                    colors.append(color)
                    slots.append(f"{node} {uniform.replace('_', ' ')} {index + 1}")
        if not colors:
            raise ValueError(f"No editable colors found for {identity}")
        result.append({"id": identity, "name": NAMES[identity], "scene": f"res://Planets/{scene}.tscn",
                       "roles": [role for role, types in ROLES.items() if identity in types],
                       "colors": colors, "slots": slots, "palette_groups": groups, "layers": layers})
    return result


def texture_pixels(settings, role, size):
    largest = max(item["sun_diameter_world"] for item in settings["size_sets"].values())
    diameter = settings["size_sets"][size][f"{role[:-1]}_diameter_world"]
    value = round(4096 * diameter / largest)
    if not 8 <= value <= 4096:
        raise ValueError(f"{role}/{size} texture must be 8..4096 pixels; got {value}")
    return value


def required_pools(settings):
    pools = []
    for size in SIZES:
        item = settings["size_sets"][size]
        if item["count"] <= 0:
            continue
        pools.append(("suns", size))
        if item["planet_count"][1] > 0:
            pools.append(("planets", size))
            if item["moon_count"][1] > 0:
                pools.append(("moons", size))
    return pools


def preflight_manifest(manifest):
    available, stale = set(), []
    for entry in manifest["entries"]:
        role, size = entry["role"], entry["size_category"]
        if role not in ROLES or size not in SIZES or entry["type"] not in ROLES[role]:
            raise ValueError("Invalid role, type, or size in collection")
        pixels = texture_pixels(manifest["settings"], role, size)
        diameter = manifest["settings"]["size_sets"][size][f"{role[:-1]}_diameter_world"]
        if entry["dimensions"] != [pixels, pixels] or entry["diameter_world"] != diameter:
            stale.append(entry["asset_id"])
        else:
            available.add((role, size))
    missing = [f"{role}/{size}" for role, size in required_pools(manifest["settings"]) if (role, size) not in available]
    return {"ready": not missing and not stale, "missing": missing, "stale": stale}
