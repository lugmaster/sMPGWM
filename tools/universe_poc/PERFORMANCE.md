# Curated universe performance

Measurements below were taken locally on Windows on 2026-11-20. They are development observations, not cross-machine guarantees. Wall-clock values depend on other activity on the workstation.

## Collection member UI verification (2026-11-21)

`python verify_browser.py` passed in an isolated store using headless Microsoft Edge at 1440 x 1000 and 390 x 844. Checks cover the grouped table without empty spacer rows, read-only eligibility flags, adding an exact saved revision independently of a dirty editor draft, updating to an externally published current revision, failed-update preservation, keyboard focus after Update, duplicate prevention, and Delete preserving both the orb library and previously saved collection pins. Screenshots and evidence are under ignored `diagnostics/browser/`.

`python -m unittest test_member_pins test_recipe_web -v` passed all 23 tests in 10.356 seconds. These checks cover member snapshot portability, explicit revision replacement, validation, and HTTP save boundaries. No new GPU capture or universe export was run for this UI change.

## Preset and texture distribution verification (2026-11-21)

`python -m unittest test_orb_model test_recipe_pipeline -v` passed all 37 tests in 7.173 seconds. New checks exercise repeated exhaustion cycles by semantic preset ID, role/size eligibility, shared sun/planet counts within each system, independent moon groups, and global per-preset frame/color tuple balancing across systems, layouts, roles and mixed small/large sizes. They also preserve surface seeds and selection independence from preset names/order.

The generated-export integration uses fixture source images and map rendering. It checks both policy fields in export metadata, actual preset/tuple distribution, and an identical first layout after increasing the requested layout count. No real GPU capture was run for this selection change.

## Cluster placement

### Configurable anchors and default_small (2026-11-21)

The saved `default_small` preset passed 303/303 geometry layouts: world seeds 0–99 and 20261120, each with layout indices 0–2. Validation covered the actual 96000 x 54000 world, 0/1/2/3 system counts, original body dimensions and planet/moon populations, and the preset's saved spacing settings. Total geometry time was 0.420 seconds, with at most three arrangement restarts. No GPU rendering was included.

All 16 layout tests passed. Default layouts for seeds 0, 123 and 20261120 matched hashes recorded before the anchor-count change. Existing collision, orbital-clearance, bounds, exact-population and connectivity validation remains in force. A further 17 HTTP/pipeline tests passed, and real Edge browser checks verified editable anchor counts and saving a zero-ultra-large, one-large universe preset at desktop/mobile widths. The checks below describe the earlier full-size Default benchmark.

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

## Recipe model verification (2026-11-20)

`verify_recipe_pipeline.py` exercised actual local Godot rendering in an isolated workspace with the bundled Default collection, one layout, the default 192,000 x 108,000 geometry, and export scale divisor 50 (3,840 x 2,160 map). This is a reduced export-resolution check, not a measurement of the default divisor-10 three-layout export.

| Run | GPU source captures | Source cache hits | Total seconds | Source preparation seconds | Derivative seconds | Map seconds |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Seed 20261120, cold | 6 | 0 | 17.48 | 8.26 | 7.61 | 1.16 |
| Same seed, alternate small-moon diameter | 0 | 6 | 2.21 | 0.01 | 0.64 | 1.18 |
| Seed 20261121, cold | 6 | 0 | 16.92 | 7.65 | 7.69 | 1.17 |

An exact repeat reused the verified completed export. Alternate diameters reused 30 derivatives and left collection revisions unchanged. Changed-seed source checksums differed. Python process peak working set was about 270 MB; this value excludes the separate Godot process. Per-capture diagnostics record renderer peak working set. The generated catalogue and screen were visually inspected: source art, transparent boundaries, orbit placement and quadrant layout rendered correctly. Timings are local observations, not cross-machine guarantees.

Evidence is retained under `workspace/recipe_verification/ef5c9c49c2e5/`, with `verification.json`, completed exports and job timing files. Workspace data is ignored by Git. Bundled sample thumbnails carry their own preview seed, source checksum and renderer provenance; they are illustrative images, not fixed world assets.

Final validation: 78 unit/integration tests passed. `verify_browser.py --demo` passed with real nine-frame capture, duplicate/stale-preview checks, independent saves and pinned generation through to completed exports. All three tabs passed the 390-pixel mobile-width check. The browser export used one layout and scale divisor 50; source captures remained 4096 square.

## Individual orb library acceptance (2026-11-20)

The reusable-orb implementation passed 105 unit/integration tests, including immutable member pins, standalone collection validation, conflicting extraction, strict HTTP publication admission, invalid-save atomicity, and protected defaults. The focused member-pin suite also passed after the final historical-empty-member recovery adjustment. JavaScript syntax and `git diff --check` passed.

`python verify_browser.py --demo` passed against an isolated store with the configured Godot renderer. The editor measured 260 pixels at a 1440-pixel viewport. All three tabs fit a 390-pixel viewport without horizontal overflow. Checks exercised all ten scene layer schemas, immediate reset and undo, exact alpha and non-default layer restoration, cancellation/focus return, stale A-to-B-to-A results, individual publication, explicit collection pins, and generation from the saved pair. A Gas Giant 2 preview with Ring disabled and alpha 191 retained three owned samples after save/load. Unsaved tuple removal left collection membership intact.

The final browser run captured nine 4096-square sources in 14.521 seconds and completed its one-layout export in 15.152 seconds (34.928 seconds for the whole workflow). The map used scale divisor 50, so this is not verification of the full default three-layout, divisor-10 workload. Screenshots and machine-readable timings are in `diagnostics/browser/evidence.json`, `recipe-editor.png`, `recipe-universe.png`, and `recipe-{builder,settings,generator}-mobile.png`. Screenshots were visually inspected for usable controls and visible rendered bodies. Browser fixture data is temporary; screenshots and timing evidence are retained.

A separate GPU pipeline check passed cold capture, exact completed-export reuse, changed body diameters, and changed world seed. Evidence is retained in `workspace/recipe_verification/17b38afa813e/verification.json` and its diagnostics. Sources remain 4096 square; maps are one layout at divisor 50.

| Run | GPU captures | Source cache hits | Total seconds |
| --- | ---: | ---: | ---: |
| Seed 20261120, cold | 6 | 0 | 17.89 |
| Same seed, alternate small-moon diameter | 0 | 6 | 2.19 |
| Seed 20261121, cold | 6 | 0 | 16.62 |

The exact repeat reused the completed export. Alternate diameters reused 30 derivatives. Changed-seed source checksums differed. These are local observations, not cross-machine performance guarantees; earlier sections retain historical baseline measurements.
