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
        stretch = config["universe"]["horizontal_stretch"]
        total_moons = 0
        central_positions = set()
        for seed in range(100):
            with self.subTest(seed=seed):
                layout = generate_layout(config, seed)
                self.assertEqual(layout["system_count"], 22)
                self.assertEqual([sum(s["size_set"] == size for s in layout["systems"])
                                  for size in ("ultra_large", "large", "medium", "small")], [1, 3, 6, 12])
                central = next(s for s in layout["systems"] if s["size_set"] == "ultra_large")
                central_positions.add((central["x"], central["y"]))
                self.assertLessEqual(central["center_radius_world"], 5000)
                self.assertGreater(central["sun"]["diameter_world"],
                                   config["size_sets"]["large"]["sun_diameter_world"])
                self.assertGreater(central["system_radius_world"],
                                   max(s["system_radius_world"] for s in layout["systems"]
                                       if s["size_set"] == "large"))
                small = [s for s in layout["systems"] if s["size_set"] == "small"]
                self.assertEqual(sum(s["placement_band"] == "interstitial" for s in small), 4)
                self.assertEqual(sum(s["placement_band"] == "outer" for s in small), 8)
                validate_layout(layout, config)
                for index, system in enumerate(layout["systems"]):
                    settings = config["size_sets"][system["size_set"]]
                    self.assert_orbital_clearance(system, settings)
                    self.assertAlmostEqual(system["center_radius_world"],
                                           math.hypot(system["x"], system["y"]), places=5)
                    self.assertAlmostEqual(system["band_radius_world"],
                                           math.hypot(system["x"] / stretch, system["y"]), places=5)
                    for other in layout["systems"][:index]:
                        separation = distance(system, other) - system["system_radius_world"] - other["system_radius_world"]
                        self.assertGreaterEqual(separation, config["universe"]["minimum_system_gap_world"])
                    for body in iter_bodies(system):
                        self.assertIsInstance(body["x"], int)
                        self.assertIsInstance(body["y"], int)
                        total_moons += body["kind"] == "moon"
        self.assertGreater(total_moons, 0)
        self.assertEqual(len(central_positions), 100)

    def test_seed_is_reproducible_and_changes_layout(self):
        config = sample_config()
        first = generate_layout(config, 123)
        self.assertEqual(first, generate_layout(config, 123))
        self.assertNotEqual(first, generate_layout(config, 124))

    def test_default_layout_uses_east_and_west_borders(self):
        config = sample_config()
        layout = generate_layout(config, config["seed"])
        outer_systems = [s for s in layout["systems"] if s["size_set"] != "ultra_large"]
        east = max(s["x"] + s["system_radius_world"] for s in outer_systems)
        west = min(s["x"] - s["system_radius_world"] for s in outer_systems)
        self.assertGreater(east, layout["width_world"] * 0.4)
        self.assertLess(west, -layout["width_world"] * 0.4)

    def test_default_pipeline_layout_seeds_fit(self):
        from generate import derived_seed

        config = sample_config()
        for index in range(config["layout_count"]):
            with self.subTest(index=index):
                layout = generate_layout(config, derived_seed(config["seed"], "layout", index))
                self.assertEqual(layout["system_count"], 22)
                validate_layout(layout, config)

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
