"""Deterministic solar-system placement with collision-free static orbital lanes."""

from __future__ import annotations

import hashlib
import math
import random


SIZE_ORDER = ("ultra_large", "large", "medium", "small")


def _distance(a: dict, b: dict) -> float:
    return math.hypot(a["x"] - b["x"], a["y"] - b["y"])


def _point(x: int, y: int, radius: float, angle: float) -> dict:
    return {"x": round(x + math.cos(angle) * radius), "y": round(y + math.sin(angle) * radius)}


def _rng(seed: int, label: str) -> random.Random:
    digest = hashlib.sha256(f"{seed}:{label}".encode()).digest()
    return random.Random(int.from_bytes(digest[:8], "big"))


def _check_range(value: list, label: str, *, integer: bool = False) -> None:
    if not isinstance(value, list) or len(value) != 2:
        raise ValueError(f"{label} must contain [minimum, maximum].")
    if any(isinstance(v, bool) or not isinstance(v, (int, float)) or not math.isfinite(v) for v in value):
        raise ValueError(f"{label} must contain finite numbers.")
    if value[0] < 0 or value[1] < value[0]:
        raise ValueError(f"{label} needs 0 <= minimum <= maximum.")
    if integer and any(not isinstance(v, int) for v in value):
        raise ValueError(f"{label} must contain integers.")


def _bands(settings: dict) -> list[dict]:
    return settings.get("placement_bands", [{"id": "default", "count": settings["count"],
                                             "center_radius_world": settings["center_radius_world"]}])


def validate_config(config: dict) -> None:
    universe = config["universe"]
    for name in ("width_world", "height_world", "placement_attempts"):
        value = universe[name]
        if type(value) is not int or value <= 0:
            raise ValueError(f"universe.{name} must be a positive integer.")
    for name in ("minimum_system_gap_world", "edge_margin_world"):
        value = universe.get(name, 0)
        if type(value) is not int or value < 0:
            raise ValueError(f"universe.{name} must be a nonnegative integer.")
    stretch = universe.get("horizontal_stretch", 1.0)
    if isinstance(stretch, bool) or not isinstance(stretch, (int, float)) or not math.isfinite(stretch) or stretch <= 0:
        raise ValueError("universe.horizontal_stretch must be a finite positive number.")
    for name in ("scale_divisor", "chunk_size_world"):
        value = config["preview"][name]
        if type(value) is not int or value <= 0:
            raise ValueError(f"preview.{name} must be a positive integer.")
    if not config["planet_types"]:
        raise ValueError("planet_types cannot be empty.")
    for name in ("variants_per_preset", "sun_variants", "moon_variants"):
        value = config["generation"][name]
        if type(value) is not int or value <= 0:
            raise ValueError(f"generation.{name} must be a positive integer.")
    for size in SIZE_ORDER:
        settings = config["size_sets"][size]
        if type(settings["count"]) is not int or settings["count"] < 0:
            raise ValueError(f"{size}.count must be a nonnegative integer.")
        for name in ("system_radius_world", "sun_diameter_world", "planet_diameter_world", "moon_diameter_world"):
            if type(settings[name]) is not int or settings[name] <= 0:
                raise ValueError(f"{size}.{name} must be a positive integer.")
        for name in ("orbit_gap_world", "moon_orbit_gap_world", "orbit_jitter_world", "system_padding_world"):
            if type(settings.get(name, 0)) is not int or settings.get(name, 0) < 0:
                raise ValueError(f"{size}.{name} must be a nonnegative integer.")
        _check_range(settings["center_radius_world"], f"{size}.center_radius_world")
        _check_range(settings["planet_count"], f"{size}.planet_count", integer=True)
        _check_range(settings["moon_count"], f"{size}.moon_count", integer=True)
        bands = _bands(settings)
        if not isinstance(bands, list) or not bands:
            raise ValueError(f"{size}.placement_bands must be a nonempty array.")
        ids = set()
        total = 0
        for band in bands:
            if not isinstance(band.get("id"), str) or not band["id"] or band["id"] in ids:
                raise ValueError(f"{size}.placement_bands needs distinct nonempty IDs.")
            ids.add(band["id"])
            if type(band["count"]) is not int or band["count"] < 0:
                raise ValueError(f"{size}.{band['id']}.count must be a nonnegative integer.")
            total += band["count"]
            _check_range(band["center_radius_world"], f"{size}.{band['id']}.center_radius_world")
        if total != settings["count"]:
            raise ValueError(f"{size}.placement_bands counts must sum to {settings['count']}.")
        if settings["sun_diameter_world"] >= settings["system_radius_world"] * 2:
            raise ValueError(f"{size}: the sun must fit inside its system envelope.")
        if settings["planet_diameter_world"] >= settings["sun_diameter_world"]:
            raise ValueError(f"{size}: planets must be smaller than the sun.")
        if settings["moon_diameter_world"] >= settings["planet_diameter_world"]:
            raise ValueError(f"{size}: moons must be smaller than planets.")


def _body(body_id: str, kind: str, type_name: str, size: str, variant: int,
          diameter: int, position: dict, parent_id: str | None, rotation: float = 0) -> dict:
    return {"id": body_id, "kind": kind, "type": type_name,
            "variant": variant,
            "sprite_id": f"{size}_{kind}_{type_name}_{variant:02d}",
            "x": position["x"], "y": position["y"], "diameter_world": diameter,
            "parent_id": parent_id, "rotation_degrees": round(rotation % 360, 6)}


def _toward(source: dict, target: dict) -> float:
    return math.degrees(math.atan2(target["y"] - source["y"], target["x"] - source["x"]))


def iter_bodies(system: dict):
    yield system["sun"]
    for planet in system["planets"]:
        yield planet
        yield from planet["moons"]


def _populate(system: dict, settings: dict, config: dict, rng: random.Random) -> None:
    generation = config["generation"]
    size = system["size_set"]
    sun_id = f"{system['id']}/sun"
    sun = _body(sun_id, "sun", rng.choice(config["sun_types"]), size, rng.randrange(3),
                settings["sun_diameter_world"], system, None, rng.uniform(0, 360))
    system["sun"] = sun
    system["planets"] = []
    planet_radius = settings["planet_diameter_world"] / 2
    moon_radius = settings["moon_diameter_world"] / 2
    planet_gap = settings.get("orbit_gap_world", 100)
    moon_gap = settings.get("moon_orbit_gap_world", 40)
    jitter = settings.get("orbit_jitter_world", 100)
    previous_outer = sun["diameter_world"] / 2
    planet_count = rng.randint(*settings["planet_count"])
    for planet_index in range(planet_count):
        moon_count = rng.randint(*settings["moon_count"])
        moon_radii = []
        moon_outer = planet_radius
        for _ in range(moon_count):
            moon_orbit = math.ceil(moon_outer + moon_gap + moon_radius + 2)
            moon_radii.append(moon_orbit)
            moon_outer = moon_orbit + moon_radius + 1
        envelope = math.ceil(moon_outer + 2)
        orbit = math.ceil(previous_outer + planet_gap + envelope + rng.randint(0, jitter) + 2)
        position = _point(0, 0, orbit, rng.uniform(0, math.tau))
        type_name = rng.choice(config["planet_types"])
        planet_id = f"{system['id']}/planet_{planet_index + 1:02d}"
        planet = _body(planet_id, "planet", type_name, size,
                       rng.randrange(generation["variants_per_preset"]), settings["planet_diameter_world"],
                       position, sun_id, _toward(position, sun))
        planet["orbit_radius_world"] = round(_distance(planet, sun), 6)
        planet["envelope_radius_world"] = envelope
        planet["moons"] = []
        for moon_index, moon_orbit in enumerate(moon_radii):
            position = _point(planet["x"], planet["y"], moon_orbit, rng.uniform(0, math.tau))
            moon_type = rng.choice(config["moon_types"])
            moon_variants = 3 if moon_type == "asteroid" else generation["moon_variants"]
            moon = _body(f"{planet_id}/moon_{moon_index + 1:02d}", "moon", moon_type, size,
                         rng.randrange(moon_variants), settings["moon_diameter_world"],
                         position, planet_id, _toward(position, sun))
            moon["orbit_radius_world"] = round(_distance(moon, planet), 6)
            planet["moons"].append(moon)
        system["planets"].append(planet)
        previous_outer = planet["orbit_radius_world"] + envelope
    for body in iter_bodies(system):
        body["color_schema"] = rng.randrange(3)
        body["sprite_name"] = f"{body['type']}_{body['color_schema'] + 1}_{body['variant'] + 1:02d}"
        body["sprite_id"] += f"_{body['color_schema']}"
    actual_radius = math.ceil(previous_outer + settings.get("system_padding_world", 300))
    if actual_radius > settings["system_radius_world"]:
        raise ValueError(f"{size}: system_radius_world is too small for separate orbital lanes; "
                         f"increase it to at least {actual_radius}, reduce body sizes or reduce planet_count/moon_count.")
    system["system_radius_world"] = actual_radius


def _check_orbit(body: dict, parent: dict) -> float:
    if body["parent_id"] != parent["id"]:
        raise ValueError(f"Incorrect parent for {body['id']}.")
    actual = _distance(body, parent)
    declared = body.get("orbit_radius_world")
    if not isinstance(declared, (int, float)) or not math.isfinite(declared) or abs(actual - declared) > 0.000002:
        raise ValueError(f"Orbit radius does not match coordinates for {body['id']}.")
    return actual


def validate_layout(layout: dict, config: dict) -> None:
    """Validate swept orbital areas, rounded positions, radial bands, and separation."""
    systems = layout["systems"]
    expected = sum(config["size_sets"][size]["count"] for size in SIZE_ORDER)
    if len(systems) != expected:
        raise ValueError(f"Expected {expected} systems, got {len(systems)}.")
    universe = config["universe"]
    gap = universe["minimum_system_gap_world"]
    margin = universe.get("edge_margin_world", 0)
    stretch = universe.get("horizontal_stretch", 1.0)
    for size in SIZE_ORDER:
        settings = config["size_sets"][size]
        selected = [system for system in systems if system["size_set"] == size]
        if len(selected) != settings["count"]:
            raise ValueError(f"Incorrect system count for {size}.")
        for band in _bands(settings):
            if sum(s["placement_band"] == band["id"] for s in selected) != band["count"]:
                raise ValueError(f"Incorrect placement band count for {size}/{band['id']}.")
    for index, system in enumerate(systems):
        settings = config["size_sets"][system["size_set"]]
        radius = system["system_radius_world"]
        band = next(b for b in _bands(settings) if b["id"] == system["placement_band"])
        distance = math.hypot(system["x"] / stretch, system["y"])
        if not band["center_radius_world"][0] <= distance <= band["center_radius_world"][1]:
            raise ValueError(f"{system['id']} is outside its radial band.")
        if radius > settings["system_radius_world"]:
            raise ValueError(f"{system['id']} exceeds its maximum system envelope.")
        if abs(system["x"]) + radius + margin > layout["width_world"] / 2 or abs(system["y"]) + radius + margin > layout["height_world"] / 2:
            raise ValueError(f"{system['id']} is outside the map bounds.")
        for other in systems[:index]:
            if _distance(system, other) < radius + other["system_radius_world"] + gap:
                raise ValueError(f"System envelopes overlap: {system['id']} and {other['id']}.")
        sun = system["sun"]
        if _distance(sun, system) != 0 or sun["parent_id"] is not None:
            raise ValueError(f"The sun must be centered in {system['id']}.")
        previous_outer = sun["diameter_world"] / 2
        ordered = sorted(system["planets"], key=lambda p: p["orbit_radius_world"])
        for planet in ordered:
            orbit = _check_orbit(planet, sun)
            envelope = planet["envelope_radius_world"]
            previous_moon_outer = planet["diameter_world"] / 2
            for moon in sorted(planet["moons"], key=lambda m: m["orbit_radius_world"]):
                moon_orbit = _check_orbit(moon, planet)
                moon_radius = moon["diameter_world"] / 2
                if moon_orbit - moon_radius < previous_moon_outer + settings.get("moon_orbit_gap_world", 40) - 0.000002:
                    raise ValueError(f"Moon orbital lanes overlap or lack clearance for {moon['id']}.")
                previous_moon_outer = moon_orbit + moon_radius
            if envelope < previous_moon_outer:
                raise ValueError(f"Planet envelope excludes its moon orbits: {planet['id']}.")
            if orbit - envelope < previous_outer + settings.get("orbit_gap_world", 100) - 0.000002:
                raise ValueError(f"Planet orbital lanes overlap or lack clearance for {planet['id']}.")
            previous_outer = orbit + envelope
        if previous_outer > radius:
            raise ValueError(f"Orbits extend outside system envelope {system['id']}.")
        bodies = list(iter_bodies(system))
        for body_index, body in enumerate(bodies):
            body_radius = body["diameter_world"] / 2
            if _distance(body, system) + body_radius > radius:
                raise ValueError(f"{body['id']} lies outside its system envelope.")
            for other in bodies[:body_index]:
                if _distance(body, other) < body_radius + other["diameter_world"] / 2:
                    raise ValueError(f"Body footprints overlap: {body['id']} and {other['id']}.")


def generate_layout(config: dict, seed: int) -> dict:
    validate_config(config)
    universe = config["universe"]
    layout = {"seed": seed, "width_world": universe["width_world"], "height_world": universe["height_world"],
              "scale_divisor": config["preview"]["scale_divisor"],
              "coordinate_convention": "Origin at universe center; +x right, +y down; rotation clockwise in degrees.",
              "diameter_convention": "Full sprite footprint, including rings or stellar flares.",
              "band_radius_convention": "hypot(x / horizontal_stretch, y); center_radius_world is actual distance.",
              "horizontal_stretch": universe.get("horizontal_stretch", 1.0), "systems": []}
    groups = []
    for size in SIZE_ORDER:
        settings = config["size_sets"][size]
        number = 0
        for band in _bands(settings):
            group = []
            for _ in range(band["count"]):
                number += 1
                system = {"id": f"{size[0].upper()}{number:02d}", "size_set": size, "x": 0, "y": 0,
                          "placement_band": band["id"], "band_range_world": band["center_radius_world"]}
                _populate(system, settings, config, _rng(seed, system["id"]))
                group.append(system)
            groups.append(group)
    # Position large envelopes first; retry the entire arrangement if a later band cannot fit.
    stretch = universe.get("horizontal_stretch", 1.0)
    gap = universe["minimum_system_gap_world"]
    margin = universe.get("edge_margin_world", 0)
    rng = _rng(seed, "centers")
    max_attempts = universe["placement_attempts"]
    last_id = ""
    for restart in range(128):
        centers = []
        failed = False
        for group in groups:
            offset = rng.uniform(0, math.tau)
            for index, system in enumerate(group):
                radius = system["system_radius_world"]
                low, high = system["band_range_world"]
                candidate = None
                for attempt in range(max_attempts):
                    if attempt < max_attempts // 2:
                        angle = offset + index * math.tau / len(group) + rng.uniform(-0.42, 0.42) * math.tau / len(group)
                    else:
                        angle = rng.uniform(0, math.tau)
                    distance = rng.uniform(low, high)
                    position = {"x": round(math.cos(angle) * distance * stretch), "y": round(math.sin(angle) * distance)}
                    actual_band_radius = math.hypot(position["x"] / stretch, position["y"])
                    if not low <= actual_band_radius <= high:
                        continue
                    if abs(position["x"]) + radius + margin > universe["width_world"] / 2 or abs(position["y"]) + radius + margin > universe["height_world"] / 2:
                        continue
                    if all(_distance(position, other) >= radius + other["system_radius_world"] + gap for other in centers):
                        candidate = position
                        break
                if candidate is None:
                    failed = True
                    last_id = system["id"]
                    break
                centers.append({**candidate, "system_radius_world": radius, "system": system})
            if failed:
                break
        if not failed:
            for center in centers:
                system = center["system"]
                system["x"], system["y"] = center["x"], center["y"]
                system["center_radius_world"] = round(math.hypot(center["x"], center["y"]), 6)
                system["band_radius_world"] = round(math.hypot(center["x"] / stretch, center["y"]), 6)
                for body in iter_bodies(system):
                    body["x"] += center["x"]
                    body["y"] += center["y"]
                layout["systems"].append(system)
            layout["placement_restarts"] = restart
            break
    else:
        raise ValueError(f"Could not place {last_id} with its orbital envelope and empty-space gap. "
                         "Widen center_radius_world bands, reduce gap/count/body sizes, or enlarge the map.")
    layout["system_count"] = len(layout["systems"])
    layout["body_count"] = sum(1 for system in layout["systems"] for _ in iter_bodies(system))
    validate_layout(layout, config)
    return layout
