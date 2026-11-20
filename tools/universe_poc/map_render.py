"""Render a generated universe using captured PixelPlanets sprites."""

from __future__ import annotations

import math
from pathlib import Path
import random

from PIL import Image, ImageDraw, ImageFont

from layout import SIZE_ORDER, iter_bodies


SIZE_COLORS = {"ultra_large": "#f28f99", "large": "#edbb72", "medium": "#7ab9cd", "small": "#b7a1d4"}


def _font(size: int, bold: bool = False):
    names = ["C:/Windows/Fonts/segoeuib.ttf" if bold else "C:/Windows/Fonts/segoeui.ttf",
             "DejaVuSans-Bold.ttf" if bold else "DejaVuSans.ttf"]
    for name in names:
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default(size=size)


def render_map(layout: dict, sprite_requests: list[dict], sprites_dir: Path,
               config: dict, output_path: Path, target_width: int | None = None) -> None:
    preview = config["preview"]
    divisor = layout["width_world"] / target_width if target_width else preview["scale_divisor"]
    width = target_width if target_width else math.ceil(layout["width_world"] / divisor)
    map_height = round(layout["height_world"] * width / layout["width_world"]) if target_width else math.ceil(layout["height_world"] / divisor)
    screen = target_width is not None
    header = 76 if screen else 140
    footer = 55 if screen else 96
    image = Image.new("RGB", (width, map_height), "#080d17")
    draw = ImageDraw.Draw(image)

    def position(body):
        return round((body["x"] + layout["width_world"] / 2) / divisor), round((body["y"] + layout["height_world"] / 2) / divisor)

    background_rng = random.Random(layout["seed"] ^ 0x51A7F13D)
    for _ in range(max(250, width * map_height // 18000)):
        x, y = background_rng.randrange(width), background_rng.randrange(map_height)
        color = background_rng.choice(("#182132", "#202d40", "#2a3748", "#344152"))
        radius = 1 if background_rng.random() < 0.94 else 2
        draw.ellipse((x - radius, y - radius, x + radius, y + radius), fill=color)

    if preview.get("draw_system_bounds", False):
        bounds = ImageDraw.Draw(image, "RGBA")
        for system in layout["systems"]:
            x, y = position(system)
            radius = system["system_radius_world"] / divisor
            bounds.ellipse((x - radius, y - radius, x + radius, y + radius), outline=(110, 128, 157, 100), width=2)

    if preview.get("draw_orbits", True):
        orbit_draw = ImageDraw.Draw(image, "RGBA")
        for system in layout["systems"]:
            x, y = position(system["sun"])
            for planet in system["planets"]:
                radius = planet["orbit_radius_world"] / divisor
                orbit_draw.ellipse((x - radius, y - radius, x + radius, y + radius), outline=(90, 111, 143, 105 if screen else 70), width=1)
                px, py = position(planet)
                for moon in planet["moons"]:
                    moon_radius = moon["orbit_radius_world"] / divisor
                    orbit_draw.ellipse((px - moon_radius, py - moon_radius, px + moon_radius, py + moon_radius),
                                       outline=(90, 111, 143, 85), width=1)

    requests = {entry["id"]: entry for entry in sprite_requests}
    textures: dict[str, Image.Image] = {}
    for system in layout["systems"]:
        for body in iter_bodies(system):
            sprite_id = body["sprite_id"]
            if sprite_id not in requests:
                raise ValueError(f"Missing sprite request for {sprite_id}.")
            if sprite_id not in textures:
                with Image.open(sprites_dir / f"{sprite_id}.png") as source:
                    textures[sprite_id] = source.convert("RGBA")
            texture = textures[sprite_id]
            pixels = max(1, round(body["diameter_world"] / divisor))
            sprite = texture.resize((pixels, pixels), Image.Resampling.LANCZOS)
            rotation = body["rotation_degrees"]
            if rotation:
                # Pillow positive angles are counterclockwise; world coordinates use +y down.
                rotated = sprite.rotate(-rotation, resample=Image.Resampling.BICUBIC, expand=True)
                sprite.close()
                sprite = rotated
            x, y = position(body)
            image.paste(sprite, (x - sprite.width // 2, y - sprite.height // 2), sprite)
            sprite.close()
    for texture in textures.values():
        texture.close()

    if preview.get("draw_grid", True):
        grid = ImageDraw.Draw(image, "RGBA")
        chunk = preview["chunk_size_world"]
        min_x = -layout["width_world"] / 2
        max_x = layout["width_world"] / 2
        min_y = -layout["height_world"] / 2
        max_y = layout["height_world"] / 2
        for index in range(math.ceil(min_x / chunk), math.floor(max_x / chunk) + 1):
            x = round((index * chunk - min_x) / divisor)
            color = (109, 132, 165, 32 if screen else 65) if index else (144, 165, 192, 90 if screen else 110)
            grid.line((x, 0, x, map_height - 1), fill=color, width=1 if index else 2)
        for index in range(math.ceil(min_y / chunk), math.floor(max_y / chunk) + 1):
            y = round((index * chunk - min_y) / divisor)
            color = (109, 132, 165, 32 if screen else 65) if index else (144, 165, 192, 90 if screen else 110)
            grid.line((0, y, width - 1, y), fill=color, width=1 if index else 2)

    draw = ImageDraw.Draw(image)
    label_font = _font(12 if screen else 23, True)
    for system in layout["systems"]:
        x, y = position(system)
        system_radius = system["system_radius_world"] / divisor
        label = f"{system['id']}  /  {len(system['planets'])} planets"
        box = draw.textbbox((0, 0), label, font=label_font)
        text_width = box[2] - box[0]
        label_height = 19 if screen else 31
        lx = max(10, min(width - text_width - 10, round(x - text_width / 2)))
        ly = min(map_height - footer - label_height - 6, round(y + system_radius + 8))
        draw.rounded_rectangle((lx - 5, ly - 3, lx + text_width + 5, ly + label_height), radius=4, fill="#101725")
        draw.text((lx, ly), label, font=label_font, fill=SIZE_COLORS[system["size_set"]])

    draw.rectangle((0, 0, width - 1, header - 1), fill="#0b111d")
    draw.line((0, header - 1, width, header - 1), fill="#344054", width=1)
    draw.text((24, 12), "UNIVERSE / PLACEMENT STUDY", font=_font(24 if screen else 43, True), fill="#e7edf5")
    scale_text = "screen overview" if screen else f"1:{divisor:g} world scale"
    draw.text((26, 46 if screen else 81), f"Seed {layout['seed']}    |    {layout['system_count']} solar systems    |    "
              f"{layout['body_count']} bodies    |    {scale_text}", font=_font(14 if screen else 25), fill="#92a5bd")
    legend_font = _font(17 if screen else 27, True)
    legend_entries = []
    legend_width = 0
    for size in SIZE_ORDER:
        text = f"{config['size_sets'][size]['count']} {size.replace('_', ' ').upper()}"
        entry_width = math.ceil(draw.textlength(text, font=legend_font)) + 50
        legend_entries.append((size, text, entry_width))
        legend_width += entry_width
    legend_x = width - legend_width - 24
    if legend_x >= 900:
        for size, text, entry_width in legend_entries:
            draw.ellipse((legend_x, 22, legend_x + 10, 32), fill=SIZE_COLORS[size])
            draw.text((legend_x + 20, 15), text, font=legend_font, fill=SIZE_COLORS[size])
            legend_x += entry_width
    bottom = map_height - footer
    draw.rectangle((0, bottom, width - 1, map_height - 1), fill="#0b111d")
    draw.line((0, bottom, width, bottom), fill="#344054", width=2)
    grid_text = f"Chunk grid: {preview['chunk_size_world']:,} world units" if preview.get("draw_grid", True) else "Chunk grid: hidden"
    draw.text((24, bottom + (7 if screen else 17)), f"{grid_text}    |    Map: {layout['width_world']:,} x {layout['height_world']:,} world units"
              "    |    Static snapshot", font=_font(14 if screen else 24), fill="#92a5bd")
    draw.text((24, bottom + (29 if screen else 53)), "Planet artwork: Deep-Fold / PixelPlanets (MIT). Layout and assembly: sMPGWM universe POC.",
              font=_font(12 if screen else 20), fill="#657b98")
    image.save(output_path)
    image.close()
