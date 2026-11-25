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
    for name in ("cluster_gap_world", "cluster_spread_world", "local_neighbor_gap_world", "arrangement_attempts"):
        if type(universe[name]) is not int or universe[name] <= 0:
            raise ValueError(f"universe.{name} must be a positive integer.")
    if universe["cluster_gap_world"] <= universe["minimum_system_gap_world"]:
        raise ValueError("Cluster gap must exceed the internal system gap.")
    if universe["local_neighbor_gap_world"] < universe["minimum_system_gap_world"] + 4:
        raise ValueError("Local neighbor gap must exceed the internal system gap by at least four world units for coordinate rounding.")
    variation = universe["cluster_shape_variation"]
    if isinstance(variation, bool) or not isinstance(variation, (int, float)) or not 0 <= variation <= 1:
        raise ValueError("Cluster shape variation must be between zero and one.")
    for name in ("scale_divisor", "chunk_size_world"):
        value = config["preview"][name]
        if type(value) is not int or value <= 0:
            raise ValueError(f"preview.{name} must be a positive integer.")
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
        _check_range(settings["planet_count"], f"{size}.planet_count", integer=True)
        _check_range(settings["moon_count"], f"{size}.moon_count", integer=True)
        if settings["sun_diameter_world"] >= settings["system_radius_world"] * 2:
            raise ValueError(f"{size}: the sun must fit inside its system envelope.")
        if settings["planet_diameter_world"] >= settings["sun_diameter_world"]:
            raise ValueError(f"{size}: planets must be smaller than the sun.")
        if settings["moon_diameter_world"] >= settings["planet_diameter_world"]:
            raise ValueError(f"{size}: moons must be smaller than planets.")
    anchor_count = config["size_sets"]["ultra_large"]["count"] + config["size_sets"]["large"]["count"]
    if not 1 <= anchor_count <= 4:
        raise ValueError("Choose between one and four total ultra-large and large anchors.")


def _body(body_id: str, kind: str, size: str, diameter: int,
          position: dict, parent_id: str | None, rotation: float = 0) -> dict:
    return {"id": body_id, "kind": kind, "size_set": size,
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
    size = system["size_set"]
    sun_id = f"{system['id']}/sun"
    sun = _body(sun_id, "sun", size,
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
        planet_id = f"{system['id']}/planet_{planet_index + 1:02d}"
        planet = _body(planet_id, "planet", size, settings["planet_diameter_world"],
                       position, sun_id, _toward(position, sun))
        planet["orbit_radius_world"] = round(_distance(planet, sun), 6)
        planet["envelope_radius_world"] = envelope
        planet["moons"] = []
        for moon_index, moon_orbit in enumerate(moon_radii):
            position = _point(planet["x"], planet["y"], moon_orbit, rng.uniform(0, math.tau))
            moon = _body(f"{planet_id}/moon_{moon_index + 1:02d}", "moon", size, settings["moon_diameter_world"],
                         position, planet_id, _toward(position, sun))
            moon["orbit_radius_world"] = round(_distance(moon, planet), 6)
            planet["moons"].append(moon)
        system["planets"].append(planet)
        previous_outer = planet["orbit_radius_world"] + envelope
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


def trim_layout(layout):
    systems = layout["systems"]
    left = min(system["x"] - system["system_radius_world"] for system in systems)
    top = min(system["y"] - system["system_radius_world"] for system in systems)
    right = max(system["x"] + system["system_radius_world"] for system in systems)
    bottom = max(system["y"] + system["system_radius_world"] for system in systems)
    layout.update(left_world=left, top_world=top,
                  width_world=right - left, height_world=bottom - top)


def validate_trim(layout):
    expected = dict(layout)
    trim_layout(expected)
    for name in ("left_world", "top_world", "width_world", "height_world"):
        if layout[name] != expected[name]:
            raise ValueError("World bounds must tightly contain all system footprints.")


def validate_layout(layout: dict, config: dict) -> None:
    """Validate orbital lanes, cluster connectivity, envelopes, and map bounds."""
    systems = layout["systems"]
    expected = sum(config["size_sets"][size]["count"] for size in SIZE_ORDER)
    if len(systems) != expected:
        raise ValueError(f"Expected {expected} systems, got {len(systems)}.")
    universe = config["universe"]
    validate_trim(layout)
    gap = universe["minimum_system_gap_world"]
    margin = universe.get("edge_margin_world", 0)
    for size in SIZE_ORDER:
        settings = config["size_sets"][size]
        selected = [system for system in systems if system["size_set"] == size]
        if len(selected) != settings["count"]:
            raise ValueError(f"Incorrect system count for {size}.")
    for index, system in enumerate(systems):
        settings = config["size_sets"][system["size_set"]]
        radius = system["system_radius_world"]
        if radius > settings["system_radius_world"]:
            raise ValueError(f"{system['id']} exceeds its maximum system envelope.")
        if abs(system["x"]) + radius + margin > universe["width_world"] / 2 or abs(system["y"]) + radius + margin > universe["height_world"] / 2:
            raise ValueError(f"{system['id']} is outside the map bounds.")
        for other in systems[:index]:
            required_gap = gap if system["cluster_index"] == other["cluster_index"] else universe["cluster_gap_world"]
            if _distance(system, other) < radius + other["system_radius_world"] + required_gap:
                raise ValueError(f"System envelopes overlap: {system['id']} and {other['id']}.")
        sun = system["sun"]
        if not settings["planet_count"][0] <= len(system["planets"]) <= settings["planet_count"][1]:
            raise ValueError(f"Incorrect planet count for {system['id']}.")
        if _distance(sun, system) != 0 or sun["parent_id"] is not None:
            raise ValueError(f"The sun must be centered in {system['id']}.")
        previous_outer = sun["diameter_world"] / 2
        ordered = sorted(system["planets"], key=lambda p: p["orbit_radius_world"])
        for planet in ordered:
            if not settings["moon_count"][0] <= len(planet["moons"]) <= settings["moon_count"][1]:
                raise ValueError(f"Incorrect moon count for {planet['id']}.")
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
            if body["size_set"] != system["size_set"] or body["diameter_world"] != settings[f"{body['kind']}_diameter_world"]:
                raise ValueError(f"Incorrect body dimensions for {body['id']}.")
            body_radius = body["diameter_world"] / 2
            if _distance(body, system) + body_radius > radius:
                raise ValueError(f"{body['id']} lies outside its system envelope.")
            for other in bodies[:body_index]:
                if _distance(body, other) < body_radius + other["diameter_world"] / 2:
                    raise ValueError(f"Body footprints overlap: {body['id']} and {other['id']}.")
    if len({system["id"] for system in systems}) != len(systems):
        raise ValueError("Duplicate system identity.")
    identities = set()
    for system in systems:
        for body in iter_bodies(system):
            if body["id"] in identities:
                raise ValueError("Duplicate body identity.")
            identities.add(body["id"])
    if layout["system_count"] != len(systems) or layout["body_count"] != len(identities):
        raise ValueError("Incorrect layout population metadata.")
    anchor_count = config["size_sets"]["ultra_large"]["count"] + config["size_sets"]["large"]["count"]
    if any(type(system["cluster_index"]) is not int or system["cluster_index"] not in range(anchor_count) for system in systems):
        raise ValueError("Cluster indices must identify a configured anchor.")
    clusters = layout["clusters"]
    quadrants = {cluster["quadrant"] for cluster in clusters}
    if len(clusters) != anchor_count or len(quadrants) != anchor_count or not quadrants.issubset(QUADRANTS):
        raise ValueError("Expected one distinct quadrant per configured anchor.")
    for index, cluster in enumerate(clusters):
        members = [system for system in systems if system["cluster_index"] == index]
        if cluster["index"] != index or len(cluster["member_ids"]) != len(members) or {system["id"] for system in members} != set(cluster["member_ids"]):
            raise ValueError("Incorrect cluster membership.")
        for size in SIZE_ORDER:
            if cluster["population"][size] != sum(system["size_set"] == size for system in members):
                raise ValueError("Incorrect cluster population metadata.")
        anchors = [system for system in members if system["size_set"] in ("large", "ultra_large")]
        if len(anchors) != 1 or anchors[0]["id"] != cluster["anchor_id"]:
            raise ValueError("Each cluster needs exactly one designated anchor.")
        anchor = anchors[0]
        sx, sy = QUADRANTS[cluster["quadrant"]]
        if anchor["x"] * sx <= 0 or anchor["y"] * sy <= 0:
            raise ValueError("Anchor is outside its assigned quadrant.")
        connected = {anchor["id"]}
        for system in members:
            distance = _distance(system, anchor)
            if distance > universe["cluster_spread_world"]:
                raise ValueError("Cluster exceeds maximum spread.")
            if system["anchor_id"] != anchor["id"] or system["quadrant"] != cluster["quadrant"]:
                raise ValueError("Incorrect cluster reference.")
            if abs(system["anchor_distance_world"] - distance) > 0.000002 or abs(system["world_center_distance_world"] - math.hypot(system["x"], system["y"])) > 0.000002:
                raise ValueError("Incorrect system distance metadata.")
        for _ in members:
            for system in members:
                if any(other["id"] in connected and _distance(system, other) <= system["system_radius_world"] + other["system_radius_world"] + universe["local_neighbor_gap_world"] for other in members):
                    connected.add(system["id"])
        if len(connected) != len(members):
            raise ValueError("Cluster contains an isolated member.")


QUADRANTS = {"northwest": (-1, -1), "northeast": (1, -1), "southwest": (-1, 1), "southeast": (1, 1)}


def generate_layout(config: dict, seed: int) -> dict:
    validate_config(config)
    universe = config["universe"]
    systems = []
    for size in SIZE_ORDER:
        for number in range(config["size_sets"][size]["count"]):
            system = {"id": f"{size[0].upper()}{number + 1:02d}", "size_set": size, "x": 0, "y": 0}
            _populate(system, config["size_sets"][size], config, _rng(seed, f"contents:{system['id']}"))
            systems.append(system)
    assignment_rng = _rng(seed, "cluster_assignment")
    anchors = [system for system in systems if system["size_set"] in ("ultra_large", "large")]
    assignment_rng.shuffle(anchors)
    anchor_count = len(anchors)
    quadrants = list(QUADRANTS)
    if anchor_count < len(quadrants):
        assignment_rng.shuffle(quadrants)
    clusters = []
    for index, (quadrant, anchor) in enumerate(zip(quadrants, anchors)):
        anchor.update(cluster_index=index, quadrant=quadrant, anchor_id=anchor["id"])
        clusters.append({"index": index, "quadrant": quadrant, "anchor_id": anchor["id"], "member_ids": [anchor["id"]]})
    allocation = list(range(anchor_count))
    assignment_rng.shuffle(allocation)
    mediums = [system for system in systems if system["size_set"] == "medium"]
    smalls = [system for system in systems if system["size_set"] == "small"]
    for number, system in enumerate(mediums):
        index = allocation[number % anchor_count]
        system.update(cluster_index=index, quadrant=clusters[index]["quadrant"], anchor_id=anchors[index]["id"])
        clusters[index]["member_ids"].append(system["id"])
    # Small populations vary between clusters; assignment is independent of anchor size.
    for system in smalls:
        index = assignment_rng.randrange(anchor_count)
        system.update(cluster_index=index, quadrant=clusters[index]["quadrant"], anchor_id=anchors[index]["id"])
        clusters[index]["member_ids"].append(system["id"])
    margin = universe["edge_margin_world"]
    half_width = universe["width_world"] / 2 - margin
    half_height = universe["height_world"] / 2 - margin
    gap = universe["minimum_system_gap_world"]
    spread = universe["cluster_spread_world"]
    rng = _rng(seed, "positions")
    last_id = "anchor"

    def fits(candidate, placed):
        radius = candidate["system_radius_world"]
        if abs(candidate["x"]) + radius > half_width or abs(candidate["y"]) + radius > half_height:
            return False
        for other in placed:
            required = gap if candidate["cluster_index"] == other["cluster_index"] else universe["cluster_gap_world"]
            if _distance(candidate, other) < radius + other["system_radius_world"] + required:
                return False
        return True

    ordered_anchors = sorted(anchors, key=lambda system: -system["system_radius_world"])
    for restart in range(universe["arrangement_attempts"]):
        placed = []
        for anchor in ordered_anchors:
            radius = anchor["system_radius_world"]
            if radius >= half_width or radius >= half_height:
                raise ValueError("Anchor envelope cannot fit map bounds; enlarge the map or reduce body dimensions.")
            sx, sy = QUADRANTS[anchor["quadrant"]]
            for _ in range(universe["placement_attempts"]):
                candidate = {**anchor, "x": sx * rng.randint(1, int(half_width - radius)),
                             "y": sy * rng.randint(1, int(half_height - radius))}
                if fits(candidate, placed):
                    placed.append(candidate)
                    break
            else:
                break
        if len(placed) != anchor_count:
            continue
        anchor_positions = {system["id"]: system for system in placed}
        failed = False
        cluster_order = list(range(anchor_count))
        rng.shuffle(cluster_order)
        for stage in (mediums, smalls):
            for index in cluster_order:
                anchor = anchor_positions[anchors[index]["id"]]
                members = sorted([system for system in stage if system["cluster_index"] == index],
                                 key=lambda system: (system["size_set"] == "small", -system["system_radius_world"]))
                orientation = rng.uniform(0, math.tau)
                variation = universe["cluster_shape_variation"]
                base_count = len(placed)
                for local_retry in range(4):
                    del placed[base_count:]
                    for system in members:
                        last_id = system["id"]
                        neighbors = [item for item in placed if item["cluster_index"] == index]
                        choices = []
                        for attempt in range(universe["placement_attempts"]):
                            neighbor = rng.choice(neighbors)
                            angle = rng.uniform(0, math.tau)
                            distance = neighbor["system_radius_world"] + system["system_radius_world"] + rng.uniform(gap + 2, universe["local_neighbor_gap_world"] - 2)
                            candidate = {**system, **_point(neighbor["x"], neighbor["y"], distance, angle)}
                            anchor_distance = _distance(candidate, anchor)
                            if anchor_distance > spread or not fits(candidate, placed):
                                continue
                            score = anchor_distance * (1 + variation * 0.3 * math.sin(angle - orientation))
                            # Prefer filling pockets close to more than one member.
                            if system["size_set"] == "small" and len(neighbors) > 1:
                                distances = sorted(_distance(candidate, other) - other["system_radius_world"] for other in neighbors)
                                score += distances[1] * 0.6
                            choices.append((score, candidate))
                            if len(choices) >= 12:
                                break
                        if not choices:
                            break
                        choices.sort(key=lambda choice: choice[0])
                        placed.append(rng.choice(choices[:3])[1])
                    else:
                        break
                else:
                    failed = True
                    break
            if failed:
                break
        if not failed:
            break
    else:
        raise ValueError(f"Could not place {last_id} with the requested cluster gaps and spread. Enlarge the map, reduce body dimensions/counts, or explicitly adjust cluster gaps/spread.")
    positions = {system["id"]: system for system in placed}
    for system in systems:
        center = positions[system["id"]]
        system["x"], system["y"] = center["x"], center["y"]
        system["world_center_distance_world"] = round(math.hypot(system["x"], system["y"]), 6)
        system["anchor_distance_world"] = round(_distance(system, positions[system["anchor_id"]]), 6)
        for body in iter_bodies(system):
            body["x"] += system["x"]
            body["y"] += system["y"]
    for cluster in clusters:
        cluster["population"] = {size: sum(system["cluster_index"] == cluster["index"] and system["size_set"] == size for system in systems) for size in SIZE_ORDER}
    layout = {"seed": seed, "width_world": universe["width_world"], "height_world": universe["height_world"],
              "scale_divisor": config["preview"]["scale_divisor"], "systems": systems, "clusters": clusters,
              "coordinate_convention": "Origin at world center; +x right, +y down; clockwise rotation in degrees.",
              "diameter_convention": "Full sprite footprint including rings and flares.",
              "placement_restarts": restart, "system_count": len(systems),
              "body_count": sum(1 for system in systems for _ in iter_bodies(system))}
    trim_layout(layout)
    validate_layout(layout, config)
    return layout
