import copy
import json
import math
from pathlib import Path
import unittest

from layout import generate_layout, iter_bodies, validate_layout


def sample_config():
    return json.loads((Path(__file__).parent / "config.json").read_text(encoding="utf-8"))


def distance(a, b):
    return math.hypot(a["x"] - b["x"], a["y"] - b["y"])


class UniverseLayoutTests(unittest.TestCase):
    def assert_orbital_clearance(self, system, settings):
        sun = system["sun"]
        planet_lanes = []
        for planet in system["planets"]:
            self.assertEqual(planet["parent_id"], sun["id"])
            orbit = distance(planet, sun)
            self.assertAlmostEqual(orbit, planet["orbit_radius_world"], places=5)
            moon_lanes = []
            swept_radius = planet["diameter_world"] / 2
            for moon in planet["moons"]:
                self.assertEqual(moon["parent_id"], planet["id"])
                moon_orbit = distance(moon, planet)
                self.assertAlmostEqual(moon_orbit, moon["orbit_radius_world"], places=5)
                half = moon["diameter_world"] / 2
                moon_lanes.append((moon_orbit - half, moon_orbit + half))
                swept_radius = max(swept_radius, moon_orbit + half)
            moon_lanes.sort()
            previous = planet["diameter_world"] / 2
            for inner, outer in moon_lanes:
                self.assertGreaterEqual(inner - previous, settings["moon_orbit_gap_world"] - 0.001)
                previous = outer
            self.assertGreaterEqual(planet["envelope_radius_world"] + 0.001, swept_radius)
            planet_lanes.append((orbit - swept_radius, orbit + swept_radius))
        planet_lanes.sort()
        previous = sun["diameter_world"] / 2
        for inner, outer in planet_lanes:
            self.assertGreaterEqual(inner - previous, settings["orbit_gap_world"] - 0.001)
            previous = outer
        self.assertLessEqual(previous, system["system_radius_world"] + 0.001)

    def test_defaults_fit_many_seeds_with_separate_orbital_lanes(self):
        config = sample_config()
        self.assertEqual(config["universe"]["width_world"] * 9,
                         config["universe"]["height_world"] * 16)
        total_moons = 0
        anchor_positions = set()
        ultra_quadrants = set()
        small_allocations = set()
        for seed in range(300):
            with self.subTest(seed=seed):
                layout = generate_layout(config, seed)
                self.assertEqual(layout["system_count"], 22)
                self.assertEqual([sum(s["size_set"] == size for s in layout["systems"])
                                  for size in ("ultra_large", "large", "medium", "small")], [1, 3, 6, 12])
                ultra = next(s for s in layout["systems"] if s["size_set"] == "ultra_large")
                anchor_positions.add((ultra["x"], ultra["y"]))
                ultra_quadrants.add(ultra["quadrant"])
                self.assertEqual(sorted(cluster["population"]["medium"] for cluster in layout["clusters"]), [1, 1, 2, 2])
                small_allocations.add(tuple(cluster["population"]["small"] for cluster in layout["clusters"]))
                validate_layout(layout, config)
                for system in layout["systems"]:
                    self.assert_orbital_clearance(system, config["size_sets"][system["size_set"]])
                    self.assertAlmostEqual(system["world_center_distance_world"], math.hypot(system["x"], system["y"]), places=5)
                    self.assertNotIn("center_radius_world", system)
                    self.assertNotIn("placement_band", system)
                    for body in iter_bodies(system):
                        self.assertIsInstance(body["x"], int)
                        self.assertIsInstance(body["y"], int)
                        self.assertNotIn("sprite_id", body)
                        total_moons += body["kind"] == "moon"
        self.assertGreater(total_moons, 0)
        self.assertEqual(len(anchor_positions), 300)
        self.assertEqual(len(ultra_quadrants), 4)
        self.assertGreater(len(small_allocations), 10)

    def test_seed_is_reproducible_and_changes_layout(self):
        config = sample_config()
        first = generate_layout(config, 123)
        self.assertEqual(first, generate_layout(config, 123))
        self.assertNotEqual(first, generate_layout(config, 124))

    def test_configuration_rejects_wrong_anchor_counts(self):
        config = sample_config()
        config["size_sets"]["large"]["count"] = 2
        with self.assertRaisesRegex(ValueError, "anchors"):
            generate_layout(config, 123)

    def test_validator_rejects_wrong_anchor_quadrant(self):
        config = sample_config()
        layout = generate_layout(config, 123)
        layout["clusters"][0]["quadrant"] = layout["clusters"][1]["quadrant"]
        with self.assertRaises(ValueError):
            validate_layout(layout, config)

    def test_validator_rejects_changed_dimensions_and_population(self):
        config = sample_config()
        original = generate_layout(config, 123)
        for field, value in (("width_world", original["width_world"] + 100),
                             ("body_count", original["body_count"] + 1)):
            layout = copy.deepcopy(original)
            layout[field] = value
            with self.assertRaises(ValueError):
                validate_layout(layout, config)
        layout = copy.deepcopy(original)
        layout["systems"][0]["sun"]["diameter_world"] -= 10
        with self.assertRaisesRegex(ValueError, "dimensions"):
            validate_layout(layout, config)

    def test_contents_do_not_change_with_placement_settings(self):
        config = sample_config()
        first = generate_layout(config, 123)
        config["universe"]["cluster_shape_variation"] = 0
        second = generate_layout(config, 123)
        for left, right in zip(first["systems"], second["systems"]):
            self.assertEqual(left["system_radius_world"], right["system_radius_world"])
            for a, b in zip(iter_bodies(left), iter_bodies(right)):
                self.assertEqual(a["x"] - left["x"], b["x"] - right["x"])
                self.assertEqual(a["y"] - left["y"], b["y"] - right["y"])

    def test_impossible_layout_has_actionable_error(self):
        config = sample_config()
        config["universe"]["placement_attempts"] = 20
        config["universe"]["width_world"] = 1000
        with self.assertRaisesRegex(ValueError, "[Pp]lace|[Bb]ounds|[Mm]ap"):
            generate_layout(config, 123)

    def test_impossible_planet_sizes_have_actionable_error(self):
        config = sample_config()
        config["size_sets"]["large"]["system_radius_world"] = 3000
        with self.assertRaisesRegex(ValueError, "[Ss]mall|[Ee]nvelope|[Rr]adius|[Oo]rbit"):
            generate_layout(config, 123)

    def test_validator_rejects_mismatched_orbit_metadata(self):
        config = sample_config()
        layout = generate_layout(config, 123)
        layout["systems"][0]["planets"][0]["orbit_radius_world"] += 500
        with self.assertRaises(ValueError):
            validate_layout(layout, config)

    def test_validator_rejects_planet_off_its_declared_orbit(self):
        config = sample_config()
        layout = generate_layout(config, 123)
        layout["systems"][0]["planets"][0]["x"] += 1000
        with self.assertRaises(ValueError):
            validate_layout(layout, config)

    def test_validator_rejects_wrong_moon_parent(self):
        config = sample_config()
        layout = generate_layout(config, 123)
        moon = next(body for system in layout["systems"] for body in iter_bodies(system)
                    if body["kind"] == "moon")
        moon["parent_id"] = "another-planet"
        with self.assertRaises(ValueError):
            validate_layout(layout, config)

    def test_validator_rejects_shared_planet_orbit_even_when_bodies_are_apart(self):
        config = sample_config()
        layout = generate_layout(config, 123)
        system = layout["systems"][0]
        first, second = system["planets"][:2]
        sun = system["sun"]
        new_x, new_y = 2 * sun["x"] - first["x"], 2 * sun["y"] - first["y"]
        dx, dy = new_x - second["x"], new_y - second["y"]
        second["x"], second["y"] = new_x, new_y
        second["orbit_radius_world"] = first["orbit_radius_world"]
        for moon in second["moons"]:
            moon["x"] += dx
            moon["y"] += dy
        self.assertGreater(distance(first, second),
                           (first["diameter_world"] + second["diameter_world"]) / 2)
        with self.assertRaisesRegex(ValueError, "[Oo]rbit|[Ll]ane"):
            validate_layout(layout, config)

    def test_validator_rejects_shared_moon_orbit_even_when_bodies_are_apart(self):
        config = sample_config()
        layout = generate_layout(config, 123)
        planet = next(planet for system in layout["systems"] for planet in system["planets"]
                      if len(planet["moons"]) >= 2)
        first, second = planet["moons"][:2]
        second["x"] = 2 * planet["x"] - first["x"]
        second["y"] = 2 * planet["y"] - first["y"]
        second["orbit_radius_world"] = first["orbit_radius_world"]
        self.assertGreater(distance(first, second),
                           (first["diameter_world"] + second["diameter_world"]) / 2)
        with self.assertRaisesRegex(ValueError, "[Oo]rbit|[Ll]ane"):
            validate_layout(layout, config)

    def test_validator_catches_overlap_after_coordinate_change(self):
        config = sample_config()
        layout = generate_layout(config, 123)
        duplicate = copy.deepcopy(layout["systems"][0])
        duplicate["id"] = "L02"
        layout["systems"][1] = duplicate
        with self.assertRaises(ValueError):
            validate_layout(layout, config)


if __name__ == "__main__":
    unittest.main()
