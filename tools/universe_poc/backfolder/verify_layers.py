"""Explicit real-GPU check of PixelPlanets layer visibility and saved recipes."""

from copy import deepcopy
import json
import os
from pathlib import Path
import time
import uuid

from PIL import Image

from collection_store import CollectionService, atomic_json
from preset_store import PresetStore, digest


EXPECTED_LAYERS = {
    "terran_wet": ["Land", "Cloud"],
    "terran_dry": ["Land"],
    "islands": ["Water", "Land", "Cloud"],
    "no_atmosphere": ["Ground", "Craters"],
    "gas_giant_1": ["Cloud", "Cloud2"],
    "gas_giant_2": ["GasLayers", "Ring"],
    "ice": ["Land", "Lakes", "Clouds"],
    "lava": ["Land", "Craters", "LavaRivers"],
    "star": ["Blobs", "Star", "StarFlares"],
    "asteroid": ["Asteroid"],
}


def complete(service, draft_id, recipe):
    job = service.start_candidates(draft_id, recipe)
    deadline = time.monotonic() + 660
    while job["status"] in ("queued", "running"):
        if time.monotonic() > deadline:
            service.cancel_job(job["id"])
            raise TimeoutError("Layer verification capture did not finish")
        time.sleep(0.2)
        job = service.job(job["id"])
    assert job["status"] == "complete", job
    batch = service.get_batch(draft_id, job["batch_id"])
    assert len(batch["frames"]) == 9
    assert batch["recipe"]["layers"] == service.normalize_recipe(recipe)["layers"]
    return job, batch


def assert_alpha(service, draft_id, batch, visible):
    for frame in batch["frames"]:
        with Image.open(service.asset_path("draft", draft_id, frame["source"])) as image:
            assert image.size == (4096, 4096)
            assert (image.getchannel("A").getbbox() is not None) == visible


def main():
    prototype = Path(__file__).resolve().parent
    defaults = json.loads((prototype / "config.json").read_bytes())
    root = prototype
    run_id = uuid.uuid4().hex
    report = root / "diagnostics/layer_verification" / (run_id + ".json")
    service = CollectionService(root, defaults)
    test_presets = root / "workspace/layer_presets" / run_id
    if os.name == "nt":
        test_presets = Path("\\\\?\\" + str(test_presets))
    service.store = PresetStore(test_presets)
    draft = service.create_draft()
    results = []
    try:
        for item in service.catalogue()["types"]:
            layers = item["layers"]
            assert [layer["id"] for layer in layers] == EXPECTED_LAYERS[item["id"]]
            assert all(layer["default_enabled"] for layer in layers)
            recipe = {"role": item["roles"][0], "type": item["id"], "seed": 374,
                      "colors": item["colors"], "dither": False}
            _, default_batch = complete(service, draft["id"], recipe)
            assert_alpha(service, draft["id"], default_batch, True)
            disabled_recipe = {**recipe, "layers": {layer["id"]: True for layer in layers}}
            # Lava rivers can contribute no pixels for a valid surface seed.
            disabled_layer = "Land" if item["id"] == "lava" else layers[-1]["id"]
            disabled_recipe["layers"][disabled_layer] = False
            _, disabled_batch = complete(service, draft["id"], disabled_recipe)
            default_hashes = [frame["sha256"] for frame in default_batch["frames"]]
            disabled_hashes = [frame["sha256"] for frame in disabled_batch["frames"]]
            assert default_hashes != disabled_hashes, item["id"]
            all_off = {**recipe, "layers": {layer["id"]: False for layer in layers}}
            _, empty_batch = complete(service, draft["id"], all_off)
            assert_alpha(service, draft["id"], empty_batch, False)
            repeat_job, repeat_batch = complete(service, draft["id"], disabled_recipe)
            metrics = json.loads((root / "diagnostics/collection_jobs" / repeat_job["id"] / "metrics.json").read_bytes())
            assert metrics["capture_count"] == 0
            assert [frame["sha256"] for frame in repeat_batch["frames"]] == disabled_hashes
            if item["id"] == "terran_wet":
                service.accept(draft["id"], disabled_batch["id"], [1], ["small"], recipe=disabled_recipe)
                saved = service.save(draft["id"], "Layer integration fixture")
                loaded = service.create_draft(preset_id=saved["preset_id"], revision=saved["revision"])
                assert loaded["entries"][0]["recipe"]["layers"] == disabled_recipe["layers"]
                service.remove(draft["id"], service.get_draft(draft["id"])["entries"][0]["asset_id"])
            result = {"type": item["id"], "layers": EXPECTED_LAYERS[item["id"]],
                      "disabled_layer": disabled_layer, "pixels_changed": True,
                      "all_off_transparent": True, "repeat_capture_count": metrics["capture_count"]}
            results.append(result)
            atomic_json(report, {"draft_id": draft["id"], "results": results})
            print(json.dumps(result), flush=True)
        store = PresetStore(prototype / "presets")
        legacy_checks = []
        for header_path in (prototype / "presets").glob("*/preset.json"):
            header = json.loads(header_path.read_bytes())
            manifest = store.load(header["id"])
            for entry in manifest["entries"]:
                if "layers" not in entry["recipe"]:
                    old_recipe = deepcopy(entry["recipe"])
                    normalized = service.normalize_recipe(old_recipe)
                    assert normalized["layers"] == {name: True for name in EXPECTED_LAYERS[entry["type"]]}
                    assert old_recipe == entry["recipe"]
            legacy_checks.append({"preset_id": header["id"], "header_sha256": digest(header_path.read_bytes())})
        atomic_json(report, {"draft_id": draft["id"], "results": results,
                             "existing_presets_checked": legacy_checks})
        print("Layer verification passed. Results: " + str(report), flush=True)
    finally:
        service.close()


if __name__ == "__main__":
    main()
