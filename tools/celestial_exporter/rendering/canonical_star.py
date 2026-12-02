"""Use the game's canonical star in external PixelPlanets authoring projects."""
from pathlib import Path

STAR = Path(__file__).resolve().parents[3] / "sMPGWM.Game/assets/world/celestial/PixelPlanets/Planets/Star"
PREFIX = "res://assets/world/celestial/PixelPlanets/"


def source_files(source):
    for path in sorted((source / "Planets").rglob("*")):
        if path.is_file() and path.parent.name != "Star":
            yield path.relative_to(source).as_posix(), path.read_bytes()
    for path in sorted(STAR.iterdir()):
        if path.suffix in (".gd", ".tscn", ".gdshader"):
            text = path.read_text(encoding="utf-8").replace(PREFIX, "res://")
            text = text.replace('"res://Planets/Planet.gd"', '"res://Planets/Star/Planet.gd"')
            yield "Planets/Star/" + path.name, text.encode()
    yield "Planets/Star/Planet.gd", (STAR.parent / "Planet.gd").read_bytes()


def copy_sources(source, destination):
    for relative, content in source_files(source):
        target = destination / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(content)
