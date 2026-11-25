"""Explicit GPU integration check for all catalogue types; never run at startup."""

import json
import argparse
from pathlib import Path
import time

from collection_store import CollectionService, atomic_json


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seed", type=int, default=243)
    args = parser.parse_args()
    root = Path(__file__).resolve().parent
    defaults = json.loads((root / "config.json").read_bytes())
    service = CollectionService(root, defaults)
    draft = service.create_draft()
    print("Verification draft:", draft["id"], flush=True)
    results = []
    for item in service.catalogue()["types"]:
        started = time.monotonic()
        recipe = {"role": item["roles"][0], "type": item["id"], "seed": args.seed,
                  "colors": item["colors"], "dither": False, "rotation_radians": 0.3}
        job = service.start_candidates(draft["id"], recipe)
        while job["status"] in ("queued", "running"):
            time.sleep(0.5)
            job = service.job(job["id"])
        if job["status"] != "complete":
            raise RuntimeError(job)
        batch = service.get_batch(draft["id"], job["batch_id"])
        assert len(batch["frames"]) == 9
        assert [frame["phase"] for frame in batch["frames"]] == [index / 9 for index in range(9)]
        assert batch["recipe"]["seed"] == recipe["seed"]
        assert batch["recipe"]["colors"] == service.normalize_recipe(recipe)["colors"]
        hashes = {frame["sha256"] for frame in batch["frames"]}
        assert len(hashes) > 1, f"{item['id']} phases have no effect"
        repeated = service.start_candidates(draft["id"], recipe)
        while repeated["status"] in ("queued", "running"):
            time.sleep(0.2)
            repeated = service.job(repeated["id"])
        assert repeated["status"] == "complete", repeated
        repeat_batch = service.get_batch(draft["id"], repeated["batch_id"])
        assert [frame["sha256"] for frame in repeat_batch["frames"]] == [frame["sha256"] for frame in batch["frames"]]
        metrics = json.loads((root / "diagnostics/collection_jobs" / repeated["id"] / "metrics.json").read_bytes())
        assert metrics["capture_count"] == 0, "Repeated recipe must reuse exact candidate pixels"
        result = {"type": item["id"], "job_id": job["id"], "batch_id": job["batch_id"],
                  "distinct_frames": len(hashes), "cache_capture_count": metrics["capture_count"],
                  "seconds": time.monotonic() - started}
        results.append(result)
        atomic_json(root / "diagnostics/collection_jobs/renderer_verification.json", {"draft_id": draft["id"], "results": results})
        print(json.dumps(result), flush=True)


if __name__ == "__main__":
    main()
