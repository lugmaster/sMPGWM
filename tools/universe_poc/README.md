# Universe layout prototype

This local tool generates static solar systems, planets, and moons for sMPGWM and exports maps for visual review. Godot renders the sprites, Python generates and validates the universe, and a browser interface edits settings and displays results. Gameplay persistence, multiplayer replication, resource extraction, and chunk simulation are outside its scope.

All tool code, presets, generated files, and logs stay under `tools/universe_poc/`. Paths below are relative to that folder unless stated otherwise. PowerShell commands run from the repository root.

## 1. Headless Godot renderer

The renderer runs unattended, but uses **offscreen GPU rendering rather than Godot's `--headless` mode**. The installed Windows headless backend uses dummy rendering and cannot capture the PixelPlanets shaders. The adapter rejects that mode; rendering requires a working graphics environment.

`godot_adapter/project.godot` configures the renderer. `godot_adapter/render_sprites.gd` loads scenes, applies sprite parameters, captures transparent PNGs through SubViewports, and exits. Python launches a small, unfocused window offscreen using `gl_compatibility` and `opengl3`.

### Inputs

The Python runner reads these settings from the configuration:

| Setting | Purpose |
| --- | --- |
| `source_project` | Absolute path to the original PixelPlanets project. |
| `godot_executable` | Absolute path to the Godot 4 executable. |
| `generation.rendering_method`, `generation.rendering_driver` | Rendering backend and graphics driver. |
| `generation.timeout_seconds` | Timeout for the sprite-rendering process. |
| `generation.variants_per_preset` | Variants per planet type and size set. |
| `generation.sun_variants`, `generation.moon_variants` | Sun and moon variants per size set. |
| `generation.max_texture_px` | Final texture width/height of the largest sun (4096 by default). Other body textures scale proportionally to their world diameters. |

For each run, Python prepares a separate `renderer/` project containing the adapter, unchanged upstream assets, and the original license. It passes two arguments after Godot's `--` separator:

```text
<sprite_requests.json> <sprites output directory>
```

The request file is a JSON array. Each sprite request requires:

| Field | Meaning |
| --- | --- |
| `id` | Unique filename-safe sprite identifier. |
| `scene` | Scene path inside `res://Planets/`. |
| `render_px` | Width and height of the complete output image in pixels. |
| `seed` | Generator seed; Python derives distinct nonzero shader-seed residues within each preset. |
| `phase` | Frozen animation phase passed to the scene's time API. |
| `rotation_radians` | Surface orientation. |

Python also records `kind`, `type`, `size_set`, `variant`, and `diameter_world`. The renderer returns one `<id>.png` per request and `render_manifest.json`, containing the request data, disk pixel size, relative scale, output dimensions, and light origin.

### Sprite behavior and attribution

Animation is frozen. The adapter renders a consistent light direction; Python map assembly orients each planet and moon's illuminated side toward its sun. Suns use Gas Giant 1 or Star. Planets use all supported terrestrial and ringed gas types; moons additionally use Asteroid. Black Hole and Galaxy are excluded.

Configured body diameters describe the **complete sprite footprint**, including rings and flares. PixelPlanets reserves twice the central disk width for sun flares and three times the disk width for ringed gas planets. Every sprite initially renders at 4096 x 4096. The largest sun retains this resolution; smaller bodies are downsampled with Lanczos filtering to `round(max_texture_px * body_diameter / largest_sun_diameter)`. Texture sizes are independent of map-export scale. Dithering defaults to off.

Artwork is generated with **PixelPlanets by Deep-Fold**:

- [Source repository](https://github.com/Deep-Fold/PixelPlanets)
- [Planet generator](https://deep-fold.itch.io/pixel-planet-generator)
- Copyright © 2020 Deep-Fold; MIT License.

Upstream scripts, shaders, and scenes are read-only, including copied files. Integration changes belong in the adapter or Python tools. Each renderer copy preserves the MIT license, generated images credit Deep-Fold, and the pipeline checks source integrity before and after rendering.

## 2. Python project

Python requires Pillow, listed in `requirements.txt`. To install dependencies into a local environment:

```powershell
python -m venv .\tools\universe_poc\.venv
.\tools\universe_poc\.venv\Scripts\python.exe -m pip install -r .\tools\universe_poc\requirements.txt
```

Use that environment's Python executable for the commands below if Pillow is not installed in the default interpreter. `start_web.cmd` automatically prefers the local `.venv` when it exists.

### Universe generation

| File | Responsibility |
| --- | --- |
| `generate.py` | Configuration, CLI overrides, run directories, seed derivation, Godot invocation, sprite checks, and provenance. |
| `layout.py` | System contents, orbital lanes, envelopes, placement, and geometry validation. |
| `map_render.py` | Pillow map assembly, lighting orientation, orbits, chunk grid, labels, and credits. |
| `config.json` | Default generation settings. |
| `presets/*.json` | Named configurations saved through the browser or prepared manually. |

Run generation directly:

```powershell
python .\tools\universe_poc\generate.py
python .\tools\universe_poc\generate.py --seed 42 --layouts 1 --no-open
python .\tools\universe_poc\generate.py --config "presets/My experiment.json"
```

Configuration files must remain inside the prototype folder. Relative `--config` paths resolve against that folder. `--seed` and `--layouts` override the supplied configuration. `open_result` controls opening the overview in an external viewer on Windows; `--no-open` suppresses it.

**Configuration**

| Settings | Meaning |
| --- | --- |
| `seed`, `layout_count`, `planet_types` | Seed, number of layouts, and planet appearance catalogue. Planet types are sampled uniformly with replacement. |
| `universe.width_world`, `height_world` | World dimensions; must retain a 16:9 ratio. |
| `universe.minimum_system_gap_world`, `edge_margin_world` | Clearance between system envelopes and from map edges, including title/credit space. |
| `universe.horizontal_stretch`, `placement_attempts` | Horizontal stretch of the center distribution and placement retry budget. |
| `size_sets.*.count`, `center_radius_world`, `placement_bands` | System counts and elliptical placement bands. When named bands are present, their counts must sum to the size set's count. |
| `size_sets.*.system_radius_world` | Maximum permitted system envelope radius. |
| `size_sets.*.sun_diameter_world`, `planet_diameter_world`, `moon_diameter_world` | Full sprite footprint diameters. |
| `size_sets.*.planet_count`, `moon_count` | Inclusive integer ranges for planets per system and moons per planet. |
| `size_sets.*.orbit_gap_world`, `moon_orbit_gap_world` | Minimum planetary and lunar orbital clearances. |
| `size_sets.*.orbit_jitter_world`, `system_padding_world` | Additional randomized planetary spacing and padding outside the outermost orbital extent. |
| `preview.scale_divisor` | World units per detailed-export pixel; world dimensions must divide evenly by this value. |
| `preview.chunk_size_world`, `draw_grid`, `draw_orbits`, `draw_system_bounds` | Visual chunk-grid size and map overlays. |

The default configuration produces three layouts, each containing 1 ultra-large, 3 large, 6 medium, and 12 small systems (22 total). The ultra-large system sits near the center with a small, reproducible offset determined by the layout seed. Wider horizontal placement spreads the surrounding systems farther east and west while preserving map margins and system clearances. Its 192,000 × 108,000 world at scale divisor 10 produces 19,200 × 10,800 detailed maps and 1,920 × 1,080 screen views. Counts and dimensions are configuration values, not fixed limits of the generator.

**Geometry and reproducibility**

System contents are generated before placing their centers. Each system's actual radius is its complete orbital extent plus padding, bounded by the configured maximum. Placement uses the normalized elliptical radius:

```text
band_radius = sqrt((x / horizontal_stretch)² + y²)
```

Only system-center distribution is stretched; envelopes and local orbits remain circular. Coordinates are centered on the universe, with positive X right and positive Y down. Body positions are rounded to integer world coordinates and checked against recorded orbital geometry.

Each planet and moon occupies a separate orbital lane. Planetary lanes reserve the complete reach of their moons, adjacent lanes remain separated, and complete orbital extents fit within their system envelope. These are static clearance rules, not orbital movement or gravitational simulation. The chunk grid is drawn above the artwork and does not affect generation.

All layouts within a run share one freshly generated sprite catalogue; there is no cross-run cache. Stable hashed seeds separate layout and sprite generation. Reproduction depends on configuration, implementation, upstream assets, engine, and graphics environment. Exact GPU pixels are not guaranteed across different hardware or engine versions.

**Outputs and diagnostics**

Each generation creates `runs/<timestamp>_seed_<seed>/` and preserves existing runs. `runs/latest.txt` updates only after successful completion. The `runs/` directory is Git-ignored.

| Output | Contents |
| --- | --- |
| `input_config.json`, `resolved_config.json` | Supplied configuration and effective settings after CLI overrides. |
| `sprite_requests.json`, `sprites/` | Rendering inputs, transparent PNGs, and `render_manifest.json`. |
| `sprite_catalogue.png` | Visual reference for the shared sprite catalogue. |
| `layout_01.json`, etc. | Positions, parent references, sprites, dimensions, orientations, and orbital geometry. |
| `universe_01.png`, `universe_01_screen.png`, etc. | Detailed and screen-sized maps. |
| `overview.png` | Comparison of the generated layouts. |
| `run.json`, `run.log`, `error.log` | Status, progress, duration, seeds, versions, implementation hashes, and failure traceback. |
| `generation_command.json`, `godot_help.txt`, `sprite_generation.log`, `godot_engine.log` | Renderer invocation and diagnostics. |
| `upstream_files.json`, `sprite_hashes.json` | Upstream source and generated-image hashes. |
| `renderer/`, `runtime/` | Renderer working copy and redirected temporary/application-data directories. |

Invalid configurations fail without relaxing spacing rules. CLI configuration errors detected before run-directory creation are printed to the terminal. Failures after directory creation retain their inputs and produce `error.log`. Browser submissions receive additional logging as described below.

### Web serving

`serve.py` uses Python's standard-library HTTP server to connect the browser to the generator and local files. Start it with:

```powershell
python -B -u .\tools\universe_poc\serve.py
```

Alternatively, double-click `start_web.cmd`. The server opens `http://127.0.0.1:8765`, binds only to localhost, and permits one generation at a time. A duplicate server cannot share the same port. Options:

```powershell
python -B -u .\tools\universe_poc\serve.py --port 8766 --no-open
```

Keep the terminal open while using the interface. Ctrl+C stops serving after any active generation finishes. Invoke Python explicitly or use the launcher so console output is attached to the terminal. Logs show startup, browser launch, generation progress, failures, and shutdown; successful status polls are omitted.

| Endpoint | Purpose |
| --- | --- |
| `GET /api/config` | Read defaults from `config.json`. |
| `POST /api/generate` | Submit a complete configuration and start generation. |
| `GET /api/status` | Read generation state, run ID, progress log, and error. |
| `GET /api/runs` | List saved runs and their images. |
| `GET /runs/<run>/<file>` | Read top-level PNG, JSON, or log output from a run. |
| `GET /api/presets` | List saved presets. |
| `GET /api/presets/<name>` | Load a named preset. |
| `POST /api/presets` | Save a new named preset. |

POST requests use JSON and the `X-Universe-Request: 1` header. Generation expects `{"config": ...}`; preset saving expects `{"name": ..., "config": ...}`. The server restricts origins and file access to the local tool's supported routes.

Each submission that reaches generation validation is saved first as a unique JSON file in `runs/_web_requests/`. If validation rejects it, the matching `.log` contains all submitted settings, the original error, UTC timestamp, validation stage, Python version, and traceback. The browser error and console identify both files. Repeated attempts are preserved separately.

Accepted submissions run `generate.py` as a separate process with `--no-open`. Its output is retained in the matching request log and streamed to the console and browser. The generator creates the normal run directory. Browser submissions do not overwrite `config.json`, and failures do not advance `runs/latest.txt`.

Presets are plain configuration JSON files in `presets/`. Save/load validates their structure and allowed scalar edits, but not generation geometry. A preset can therefore preserve a configuration that produces a generation error. Existing names are not overwritten. Presets must match the current configuration structure and its read-only text settings. See [preset file rules](presets/README.md).

**Verification**

```powershell
python -B -m unittest discover -s tools/universe_poc -p "test_*.py" -v
```

`test_layout.py` covers repeatability, distribution, geometry, and clearance. `test_pipeline.py` covers configuration and sprite requests. `test_web.py` covers generation requests, diagnostics, outputs, presets, concurrency, and local request/file restrictions using a substitute subprocess. The generation pipeline separately verifies sprite dimensions, nonempty pixels, and unchanged upstream files.

Each type has three editable color schemas (the upstream default and two seeded hue variations). Asteroid, Star, and Gas Giant 1 have nine sprites each (three patterns times three schemas); other types use the configured variant count. Layouts randomly select a type, sprite pattern, and schema. Color swatches are editable in the web interface and saved with presets. Existing presets need the new type lists, color schemas, and dither setting.

Catalogue examples and JSON `sprite_name` values use `type_colorSchema_order`, such as `star_1_01` or `terran_wet_3_09`. Schema and order labels start at one; schema 1 is the default palette. Each pattern keeps the same seed, phase, and orientation across its palettes. Disk filenames retain size and body-kind prefixes to distinguish texture resolutions.

With the default configuration, each size set contains:

| Body kind | Types | Schemas per type | Patterns per schema | Combinations |
| --- | ---: | ---: | ---: | ---: |
| Sun | 2 | 3 | 3 | 18 |
| Moon | 8 | 3 | 3 | 72 |
| Planet | 7 | 3 | 9 | 189 |

This is 279 combinations per size set and 1,116 rendered files across all four size sets. A random universe samples this catalogue; it does not guarantee that every combination appears in a map. The sprite catalogue shows every generated combination. Previously saved run images are static and require a new generation to reflect code or setting changes.

## 3. HTML/JavaScript web interface

The interface consists of `web/index.html`, `web/app.js`, and `web/styles.css`. It uses plain HTML, JavaScript, and CSS with no build step, npm dependencies, external assets, or internet services. Open it through the Python server; opening `index.html` as a local file displays launcher instructions because a browser cannot execute Python directly.

1. **Edit settings.** Numeric fields, range endpoints, and preview toggles are grouped by run, universe, size set, preview, and sprite generation. Hover a dotted setting label or focus its input to see its effect, default from `config.json`, minimum, maximum, and any dependent limits. Range headings and color swatches also have help; Escape dismisses it. These explanations do not add validation. Summary values show system count, world dimensions, and detailed export dimensions.
2. **Save or load a preset.** Enter a name and choose **Save preset**, or select a saved name and choose **Load preset**. These actions do not generate images. **Reset settings** restores the defaults loaded from `config.json` when the page opened.
3. **Generate.** Choose **Generate universe** to submit the current settings. The page polls progress, displays errors and diagnostic paths, and selects the completed run when generation finishes.
4. **Review results.** Select a saved iteration and view its overview, screen maps, or sprite catalogue. Open a layout's full-detail PNG separately for closer inspection. Saved iterations remain available for comparison.

The interface preserves noneditable configuration values, including source and executable paths, rendering backend, and planet type IDs. Change those in `config.json`. Numeric integer inputs support values up to `2^53 - 1`; larger seeds require the CLI.

Generation and preset controls are disabled during their active requests or when disconnected. Saved images remain browsable while generation runs. Form edits apply to the next submitted run; they do not change defaults. Reloading the page starts with those defaults, so save a preset to retain edited settings.
