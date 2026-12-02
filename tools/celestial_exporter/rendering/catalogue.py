"""PixelPlanets type catalogue and palette slots read from upstream scenes."""

from .canonical_star import STAR
from pathlib import Path
import re

SIZES = ("large", "medium", "small")
BODY_ROLES = ("suns", "planets", "moons")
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
        path = STAR / "Star.tscn" if identity == "star" else Path(source) / "Planets" / (scene + ".tscn")
        text = path.read_text(encoding="utf-8")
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
                       "roles": list(BODY_ROLES),
                       "colors": colors, "slots": slots, "palette_groups": groups, "layers": layers})
    return result
