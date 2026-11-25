from copy import deepcopy
import json
from pathlib import Path
import shutil
import tempfile
import threading
import unittest
from unittest.mock import patch

from PIL import Image

from collection_catalogue import SCENES, preflight_manifest, read_types
from collection_store import CollectionService, atomic_json
from preset_store import digest

ROOT = Path(__file__).resolve().parent


class CollectionTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.defaults = json.loads((ROOT / "config.json").read_bytes())
        self.service = CollectionService(self.temporary.name, self.defaults)

    def batch(self, draft_id, role="moons", kind="asteroid", layers=None):
        fields = {"role": role, "type": kind, "seed": 12}
        if layers is not None:
            fields["layers"] = layers
        recipe = self.service.normalize_recipe(fields)
        batch_id = "c" * 32
        directory = self.service._draft_root(draft_id) / "candidates" / batch_id
        frames = []
        for index in range(9):
            relative = f"candidates/{batch_id}/frame_{index + 1:02d}"
            target = self.service._draft_root(draft_id) / relative
            target.mkdir(parents=True)
            with Image.new("RGBA", (4096, 4096), (index * 20, 10, 20, 255)) as image:
                image.save(target / "source.png")
                image.thumbnail((192, 192))
                image.save(target / "thumbnail.png")
            frames.append({"frame_number": index + 1, "phase": index / 9,
                           "source": relative + "/source.png", "thumbnail": relative + "/thumbnail.png",
                           "sha256": digest((target / "source.png").read_bytes())})
        (directory / "LICENSE.PixelPlanets").write_text("Test fixture attribution")
        atomic_json(directory / "batch.json", {"id": batch_id, "recipe": recipe, "frames": frames, "status": "complete"})
        draft = self.service.get_draft(draft_id)
        draft["batches"].append(batch_id)
        self.service._write_draft(draft)
        return batch_id, recipe

    def test_accept_revision_copy_rebuild_and_independence(self):
        draft = self.service.create_draft()
        batch, recipe = self.batch(draft["id"], layers={"Asteroid": False})
        result = self.service.accept(draft["id"], batch, [1, 4, 9], ["large", "small"], recipe)
        self.assertEqual(len(result["entries"]), 6)
        self.assertEqual({entry["recipe"]["phase"] for entry in result["entries"]}, {0, 3 / 9, 8 / 9})
        self.assertEqual(len(self.service.accept(draft["id"], batch, [1, 4], ["large"], recipe)["entries"]), 6)
        saved = self.service.save(draft["id"], "First")
        original = self.service.store.load(saved["preset_id"], saved["revision"])
        self.assertTrue(all(entry["recipe"]["layers"] == {"Asteroid": False} for entry in original["entries"]))
        loaded = self.service.create_draft(preset_id=saved["preset_id"], revision=saved["revision"])
        self.assertTrue(all(entry["recipe"]["layers"] == {"Asteroid": False} for entry in loaded["entries"]))
        edited = deepcopy(result["settings"])
        edited["size_sets"]["large"]["moon_diameter_world"] += 20
        changed = self.service.update_settings(draft["id"], edited)
        self.assertEqual(len(changed["readiness"]["stale"]), 3)
        with self.assertRaisesRegex(ValueError, "rebuild"):
            self.service.save(draft["id"], "First")
        rebuilt = self.service.rebuild(draft["id"])
        self.assertEqual(rebuilt["readiness"]["stale"], [])
        self.assertTrue(all(entry["recipe"]["layers"] == {"Asteroid": False} for entry in rebuilt["entries"]))
        copied = self.service.save(draft["id"], "Independent", save_as=True)
        self.assertNotEqual(copied["preset_id"], saved["preset_id"])
        shutil.rmtree(self.service.root / "workspace")
        self.assertEqual(self.service.store.load(saved["preset_id"], saved["revision"]), original)
        self.assertEqual(len(self.service.store.load(copied["preset_id"])["entries"]), 6)
        sprite = original["entries"][0]["sprite"]
        original_source = original["entries"][0]["source"]
        self.service.store.path(saved["preset_id"], original_source).write_bytes(b"altered unrelated source")
        self.assertTrue(self.service.asset_path("preset", saved["preset_id"], sprite).is_file())
        self.service.store.path(saved["preset_id"], sprite).write_bytes(b"altered sprite")
        with self.assertRaisesRegex(ValueError, "altered"):
            self.service.asset_path("preset", saved["preset_id"], sprite)

    def test_reject_stale_controls_and_nonmember_images(self):
        draft = self.service.create_draft()
        batch, recipe = self.batch(draft["id"])
        recipe["seed"] += 1
        with self.assertRaisesRegex(ValueError, "settings changed"):
            self.service.accept(draft["id"], batch, [1], ["small"], recipe)
        recipe["seed"] -= 1
        recipe["layers"]["Asteroid"] = False
        with self.assertRaisesRegex(ValueError, "settings changed"):
            self.service.accept(draft["id"], batch, [1], ["small"], recipe)
        with self.assertRaises(ValueError):
            self.service.asset_path("draft", draft["id"], "draft.json")
        with self.assertRaises(ValueError):
            self.service.asset_path("draft", draft["id"], "../../config.json")
        self.assertTrue(self.service.asset_path("draft", draft["id"], f"candidates/{batch}/frame_01/thumbnail.png").is_file())

    def test_catalogue_roles_sizes_and_coverage(self):
        catalogue = self.service.catalogue()
        self.assertEqual([size["pixels"]["suns"] for size in catalogue["sizes"]], [4096, 2048, 1434, 819])
        star = next(item for item in catalogue["types"] if item["id"] == "star")
        self.assertEqual([group["count"] for group in star["palette_groups"]], [1, 4, 2])
        gas = next(item for item in catalogue["types"] if item["id"] == "gas_giant_2")
        self.assertEqual(len(gas["colors"]), 12)
        with self.assertRaises(ValueError):
            self.service.normalize_recipe({"role": "suns", "type": "asteroid"})
        settings = deepcopy(self.defaults)
        for item in settings["size_sets"].values():
            item["planet_count"] = [0, 0]
        status = preflight_manifest({"settings": settings, "entries": []})
        self.assertEqual(len(status["missing"]), 4)

    def test_layer_options_follow_direct_children_and_scene_visibility(self):
        source = Path(self.temporary.name) / "source"
        for scene in SCENES.values():
            path = source / "Planets" / (scene + ".tscn")
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text('''[gd_scene load_steps=2 format=3]
[sub_resource type="ShaderMaterial" id="Shader"]
shader_parameter/colors = PackedColorArray(1, 0, 0, 1)
[node name="Root" type="Control"]
[node name="Land" type="ColorRect" parent="."]
material = SubResource("Shader")
[node name="HiddenAtmosphere" type="ColorRect" parent="."]
visible = false
[node name="Nested" type="ColorRect" parent="Land"]
''', encoding="utf-8")
        for item in read_types(source):
            self.assertEqual(item["layers"], [
                {"id": "Land", "label": "Land", "default_enabled": True},
                {"id": "HiddenAtmosphere", "label": "HiddenAtmosphere", "default_enabled": False}])

    def test_layer_defaults_validation_and_recipe_identity(self):
        recipe = self.service.normalize_recipe({"role": "planets", "type": "terran_wet"})
        self.assertEqual(recipe["layers"], {"Land": True, "Cloud": True})
        changed = deepcopy(recipe)
        changed["layers"]["Cloud"] = False
        self.assertNotEqual(self.service.normalize_recipe(changed), recipe)
        self.assertEqual(self.service.normalize_recipe(changed)["colors"], recipe["colors"])
        for layers in (None, [], {}, {"Land": True}, {"Land": True, "Cloud": 0},
                       {"Land": True, "Cloud": True, "../Other": False}):
            with self.subTest(layers=layers), self.assertRaisesRegex(ValueError, "Layers"):
                self.service.normalize_recipe({"role": "planets", "type": "terran_wet", "layers": layers})
        offline_defaults = deepcopy(self.defaults)
        offline_defaults["source_project"] = str(Path(self.temporary.name) / "missing_source")
        offline = CollectionService(self.temporary.name, offline_defaults)
        self.assertEqual(offline.normalize_recipe(changed)["layers"], changed["layers"])

    def test_layer_change_changes_accepted_identity(self):
        draft = self.service.create_draft()
        batch, recipe = self.batch(draft["id"])
        first = self.service.accept(draft["id"], batch, [1], ["small"], recipe)["entries"][0]
        batch_file = self.service._draft_root(draft["id"]) / "candidates" / batch / "batch.json"
        changed = json.loads(batch_file.read_bytes())
        changed["recipe"]["layers"]["Asteroid"] = False
        atomic_json(batch_file, changed)
        entries = self.service.accept(draft["id"], batch, [1], ["small"], changed["recipe"])["entries"]
        self.assertEqual(len(entries), 2)
        self.assertNotEqual(entries[1]["source_id"], first["source_id"])
        self.assertNotEqual(entries[1]["asset_id"], first["asset_id"])

    def test_recipe_preserves_alpha_light_and_named_palette(self):
        colors = ["#12345600", "#abcdef7f", "#aabbccff"]
        recipe = self.service.normalize_recipe({"role": "moons", "type": "asteroid", "seed": 89,
                                                "colors": colors, "palette_name": "amber", "rotation_radians": 0.75,
                                                "light_origin": [0.1, 0.9]})
        self.assertEqual(recipe["colors"], colors)
        self.assertEqual(recipe["palette_label"], "amber")
        self.assertEqual(recipe["light_origin"], [0.1, 0.9])
        self.assertEqual(recipe["rotation_radians"], 0.75)
        self.assertEqual(self.service.normalize_recipe(recipe), recipe)

    def test_cancelled_job_cannot_accept_or_change_collection(self):
        draft = self.service.create_draft()
        entered, finished = threading.Event(), threading.Event()

        def cancelled_capture(root, defaults, directory, recipe, job, cancel):
            entered.set()
            cancel.wait(5)
            finished.set()
            raise InterruptedError("Cancelled")

        with patch("collection_store.capture", side_effect=cancelled_capture):
            job = self.service.start_candidates(draft["id"], {"role": "moons", "type": "asteroid"})
            self.assertTrue(entered.wait(5))
            self.service.cancel_job(job["id"])
            self.assertTrue(finished.wait(5))
            self.service.workers[job["id"]].join(timeout=5)
            with self.assertRaises(ValueError):
                self.service.accept(draft["id"], job["batch_id"], [1], ["small"])
            self.assertEqual(self.service.get_draft(draft["id"])["entries"], [])


if __name__ == "__main__":
    unittest.main()
