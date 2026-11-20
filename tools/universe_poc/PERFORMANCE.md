# Curated universe performance

Measurements below were taken locally on Windows on 2026-11-20. They are development observations, not cross-machine guarantees. Wall-clock values depend on other activity on the workstation.

## Cluster placement

The benchmark generated seeds 0 through 599 with the current default configuration: a 192,000 by 108,000 world, 22 systems (1 ultra-large, 3 large, 6 medium, 12 small), unchanged body dimensions, a 3,500-unit internal envelope gap, an 8,000-unit inter-cluster gap, a 65,000-unit maximum anchor-relative spread, and a 9,500-unit local neighbor gap. Each generated layout ran the geometry validator, including orbital clearance, map bounds, exact populations, quadrant anchors, and cluster connectivity.

| Measurement | Result |
| --- | ---: |
| Successful seeds | 600 / 600 |
| Total layout time | 26.587 seconds |
| Median time per layout | 0.0191 seconds |
| Maximum time per layout | 1.660 seconds |
| Maximum arrangement restarts | 242 |
| Configured arrangement attempt budget | 512 |

The initial 128-attempt budget failed on two of the first 300 seeds. Those layouts fit without changing map dimensions, clearances, counts, or body sizes when the budget increased. The final defaults use 512 attempts. This finite seed sample does not establish success for every seed or for edited settings. Exhausted placement budgets return an actionable error and never weaken geometric constraints.

The tracked layout tests exercise 300 seeds and reproducibility. The one-off 600-seed benchmark script is retained under ignored `diagnostics/cluster_benchmark.py`. The full geometry-validation work is included in these timings; image decoding, appearance assignment, source captures, and map assembly are excluded. Additional validation added after this benchmark can slightly increase layout time.

Geometry-only screen previews for seeds 0, 37, and 64 were inspected for varied anchor positions, asymmetric populations, readable cluster labels, and empty separation between cluster envelopes. They are diagnostic images, not the curated demonstration preset.

## Image work and memory

Universe generation uses accepted preset images and performs zero GPU captures. Candidate authoring captures nine fixed-recipe phases at 4096 by 4096. Each uncompressed RGBA source occupies approximately 64 MiB, excluding image-library and renderer overhead.

Map assembly caches resized sprites at their actual map-display dimensions using an LRU cache with a 64 MiB resident budget. Images larger than that budget are used once and immediately removed. Full-resolution originals are not retained in this cache. The budget is not a process-wide memory bound: the map canvas, a decoded source, its conversion/resizing intermediates, and a rotated sprite can coexist. At the default export scale of 10, the RGB map canvas alone occupies approximately 593 MiB. The configured 300-million-pixel map limit is an input bound, not a guarantee that every permitted export fits available RAM.

The placement benchmark excludes image work. The following collection and export measurements cover separate runs; they are not a single end-to-end benchmark. Universe job diagnostics record layout, map, and total elapsed time separately for actual exports.

## Collection captures and candidate reuse

`python verify_collection_renderer.py --seed 244` exercised all ten allowed types
with fixed palettes, lighting, orientation, and seed. Each type produced nine
distinct phase hashes at 4096 square. A second request for each recipe reused the
same image hashes with zero captures. The run verified 90 original captures plus
90 reused candidates; no candidates were accepted implicitly. Asteroid rotation,
Star layers, and ringed gas planets all passed. Upstream source fingerprints were
unchanged after capture.

| Measurement | Result |
| --- | ---: |
| Per-type capture, thumbnail, and cache installation time | 4.75–6.30 seconds |
| Renderer peak working set across types | 387.1–387.8 MiB |
| Python authoring process peak working set | 157.0 MiB |
| Captures on exact recipe reuse | 0 |

These per-type times exclude renderer preparation. Memory uses Windows process
peak working sets, excluding dedicated GPU memory. The real Godot executable is
launched directly: the small Windows console wrapper would otherwise hide the
renderer process from both memory measurement and cancellation.

A separate Asteroid comparison (seed 911) measured the complete authoring call:
4.797 seconds with nine new captures versus 0.061 seconds for verified reuse,
with identical source hashes. The cache-hit backend phase itself took 0.052
seconds. This compares the same current workflow with a missing recipe cache and
then a populated recipe cache. It is not a comparison against the removed legacy
automatic catalogue or an unoptimized map renderer. The prepared renderer and OS
file cache were already warm in both measurements.

Real cancellation was exercised after one of nine images completed. The engine
process stopped, the batch became cancelled, and draft collections stayed empty.
Detailed results are in ignored `diagnostics/collection_jobs/renderer_verification.json`
and `diagnostics/collection_comparison.json`. The comparison script is retained at
`diagnostics/collection_benchmark.py`. Future preset saves record their duration,
entry count, and authoring process peak memory under `diagnostics/collection_jobs`.


## Browser-authored demonstration export

The UI selected frames 1, 4, and 7 from Star, Terran Wet, and Asteroid, accepting each into all four size categories (36 entries). Preset `4a758ce1bfa848abbacb787525cdcd75`, revision `d0ff3d6d0cbcf66eb1a67389271bbcf47fd6441c2f267579525f8d43d39e9565`, generated three full-resolution layouts with seed 20261120.

A fresh CLI process measured 12.49 seconds total export time: 0.092 seconds for layouts/appearance assignment and 12.06 seconds for maps/screens. The layouts needed 0, 1, and 1 arrangement restarts. GPU captures: zero. Initial process peak working set was 27.45 MiB; final process peak was 1,031.92 MiB. The earlier browser-server run took 15.85 seconds, with concurrent development activity. These are current-implementation observations, not a controlled map-cache speedup comparison. Outputs and exact dependency fingerprints are retained in the semantic export directories.
