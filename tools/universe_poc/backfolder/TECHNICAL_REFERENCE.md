# Universe Workshop technical reference

Implementation reference for `tools/universe_poc`, reviewed 2026-11-22. Use this booklet when continuing development or starting a future conversation about the universe tool. [README.md](README.md) covers normal usage; [IMPLEMENTATION_PLAN.md](IMPLEMENTATION_PLAN.md) preserves the design requirements; [PERFORMANCE.md](PERFORMANCE.md) records verification workloads and measurements.

## Contents

- [Scope and starting context](#scope-and-starting-context)
- [Core contracts](#core-contracts)
- [Domain model and identities](#domain-model-and-identities)
- [Libraries and storage](#libraries-and-storage)
- [Editor state and save boundaries](#editor-state-and-save-boundaries)
- [Geometry and size semantics](#geometry-and-size-semantics)
- [Deterministic selection and rendering](#deterministic-selection-and-rendering)
- [Export and provenance](#export-and-provenance)
- [Modules and API map](#modules-and-api-map)
- [Historical data and extraction](#historical-data-and-extraction)
- [Verification and change checklist](#verification-and-change-checklist)

## Scope and starting context

Universe Workshop is a local Python/Pillow web application with Godot rendering through PixelPlanets. It authors reusable orb recipes, composes saved collections, and generates deterministic universe layouts and self-contained image exports. It does not implement the C# game's runtime world loader, shared texture resource manager, gameplay, or networking.

The parent project is sMPGWM, a Godot/C# top-down co-op space shooter using GodotSteam MultiplayerPeer. Changes in this tool must not silently alter game code, upstream scenes/shaders, or network schemas. Repository guidance remains in [AGENTS.md](../../AGENTS.md).

For future conversations, provide this file and the specific module or issue. Establish whether the requested change concerns orb appearance, collection membership, universe geometry, export rendering, or future gameplay integration before changing their contracts.

## Core contracts

| Area | Contract |
| --- | --- |
| Authored libraries | Individual orb presets, orb collections, and universe generation presets are independent. |
| Generation inputs | Exactly one saved collection revision and one saved universe revision, plus world seed. The individual library is not a third run input. |
| Publication | An orb needs a name, valid construction/provenance, nonempty roles/sizes and at least one valid unique tuple. Candidate previews alone are insufficient. |
| Draft isolation | Orb drafts and their colors are separate from collection members. Saving an orb never adds it to a collection or advances a pin. |
| Collection readiness | Empty/incomplete collections can save; generation requires all 12 role/size cells, regardless of enabled populations. |
| Portability | Collections own exact member envelopes and palettes; generation does not resolve live individual-library revisions. |
| Determinism | Stable IDs and versioned hash streams drive selection and surfaces. Names, timestamps and cache availability do not seed them. |
| Defaults | Default collection and universe identities are protected. Save As creates a different container with a nonreserved name. |
| Pixel fidelity | Capture 4096-square RGBA sources. Resize directly from originals and retain alpha, provenance and attribution. |

## Domain model and identities

### Scene, role and size

A PixelPlanets type selects a supported construction scene. Roles are `suns`, `planets`, `moons`; sizes are `ultra_large`, `large`, `medium`, `small`. All ten supported scenes allow all seven nonempty role subsets and all fifteen nonempty size subsets. Black Hole and Galaxy are excluded from the catalogue. Legacy format-one modules retain their older role rules; do not copy those restrictions into the recipe editor.

Eligibility is the Cartesian product of an orb's roles and sizes. For example, planets/moons plus large/small covers four cells. Per-role size exceptions require separate presets. A collection cannot include the same semantic orb ID twice, even at different revisions.

### Orb, color and tuple

An orb contains `orb_preset_id`, `name`, `model_version`, `scene_type`, `body_roles`, `size_types`, `construction`, `seed_policy`, `seed_salt`, `tuples`, `provenance` and a normalized `revision`.

Construction contains the scene resource path, fixed source resolution, exact layer booleans, palette-group schema, base rotation in radians, light origin and dither. Saved provenance identifies upstream, adapter, engine and renderer compatibility.

Colors use `format_version: 1`, a name, scene/slot/group compatibility, exact lowercase `#rrggbbaa` values, and `color_preset_id`. Hidden-layer colors remain present. The canonical ID is SHA-256 of `[scene_type, slots, rgba]`; palette groups are separately validated against the scene. Labels do not affect identity. Renaming a color does not reweight sampling; editing RGBA creates a new identity.

A tuple has exactly two fields:

```json
{"frame_index": 0, "color_preset_id": "<canonical color content hash>"}
```

Store indices 0 through 8, display Frame 1 through 9, and render phase `frame_index / 9`. Subsets retain original indices. Uniqueness is frame plus canonical color identity. Equivalent palette aliases cannot duplicate probability weight.

### Distinguish the revision fields

| Field | Meaning |
| --- | --- |
| `orb_preset_id` | Stable 32-hex semantic identity allocated with the draft's salt before its first preview. |
| Orb `revision` | Hash of the normalized orb recipe excluding its own revision field, with sorted roles, sizes and tuples. Includes name and eligibility as well as construction. It is not just a shader/settings hash. |
| Library `revision` / header `current_revision` | SHA-256 of the complete immutable library envelope bytes. Includes kind, name and owned content. |
| Collection `member_pins[].revision` | Exact individual library envelope hash. Different from the orb recipe hash above. |
| Export body `orb_preset_revision` | Orb recipe revision. |
| Export body `orb_library_revision` | Individual envelope pin; null for historical version-two collections without pins. |
| Source/derivative IDs | Rendering cache identities, independent of the library envelope revision. |

Saving does not itself regenerate the semantic ID or salt; explicitly editing the salt changes surface-seed inputs. Save As for an individual creates another ID; the salt may stay the same, but the new ID changes surface-seed inputs. Inherited samples rendered under the old ID are hidden. Collection Save As preserves member IDs and pins. Loading never creates a new ID. Renaming can change a revision hash but does not reseed surfaces.

## Libraries and storage

All current library headers and envelopes use `format_version: 2`. The manifest kinds are `orb_preset`, `orb_collection` and `universe_preset`. Do not confuse the envelope version with collection content `model_version`.

Individual content uses `model_version: 2`, `seed_policy`, a one-element `orb_presets` array, and referenced `colors`. Individual orb model version is also 2. New collection content uses version 3:

```text
model_version: 3
seed_policy: shared-preset-sha256-v1
orb_presets: complete member recipes
colors: complete referenced color definitions
member_pins:
  - orb_preset_id: semantic ID
    revision: SHA-256 of manifest below
    manifest:
      format_version: 2
      kind: orb_preset
      name: saved orb name
      content: complete individual orb content
```

Version-three validation checks the owned envelope hash, member identity, exact recipe snapshot and compatible color contents. Version-two snapshots remain readable without the library. Their unchanged valid members can be wrapped into owned pins when explicitly copied or resaved; historical empty members are recovery drafts only.

HTTP collection submission admits pins already owned by the selected saved source, or exact individual revisions present in the library. It rejects newly supplied unpublished drafts and fabricated envelopes. Unchanged subsets of historical source members are allowed, so removal need not publish new orbs. Internal conversion helpers are an explicit migration path, not a general editor save shortcut.

```text
orb_presets/<id>/
orb_collections/<id>/
  preset.json                    # header and current revision pointer
  revisions/<sha256>.json        # immutable envelopes
  previews/                      # optional owned samples and checksum manifest
  attribution/LICENSE.PixelPlanets
universe_presets/<id>/           # header/revisions; universe settings only
  preset.json
  revisions/<sha256>.json
defaults/                       # bundled definitions, samples and attribution
workspace/orb_drafts/            # preview jobs, not published orb recipes
workspace/renderer/              # isolated renderer copies
cache/orb_sources/<source-id>/
cache/orb_derivatives/<id>/
exports/<16-hex-run-id>/
diagnostics/{collection_jobs,universe_jobs}/
```

`PresetStore.write` installs immutable files with collision checking and atomically replaces mutable headers. Normal editor/API publication validates recipe and name requirements before installing files or advancing pointers; lower-level copy helpers are not a substitute for service admission. Optional previews are checked separately and may be missing without invalidating the recipe. Disposable caches are verified and rebuilt when needed; they are not authored library revisions.

Protected IDs from [recipe_store.py](recipe_store.py):

- Collection Default: `398829fe02475f66ba9c01b3a00d8c91`.
- Universe Default: `1cfcc6e222805623a42e25f9c33a1263`.

The name Default is reserved ignoring case and outer whitespace. Startup installs absent defaults only. The bundled collection contains Default Sun (Star, suns, all sizes) and Desert (Terran Dry, planets/moons, all sizes), both using frames 1, 4 and 7. Their palettes are upstream artwork, not a newly authored sand palette.

## Editor state and save boundaries

[web/app.js](web/app.js) tracks separate orb, collection and universe dirty state. An orb working draft owns its editable colors and samples. Collection membership uses saved snapshots; an edited member must be saved individually and explicitly repinned.

The collection's orb/revision dropdowns select saved library entries independently of the editor draft. Its table groups a name/pinned-revision/action row with one subordinate row per assigned role; size flags are read-only and repeat the preset-wide eligibility. Delete removes only draft membership. Update resolves the same orb ID's current saved revision at click time and explicitly replaces its owned pin/snapshot, refreshing eligibility and coverage. A current pin is a no-op; failed updates retain the old snapshot. Both actions require collection save to publish changes. Collection generation guards reject late member responses after other collection edits or loads. Historical snapshots without library pins remain visible and usable; Update requires the original library entry.

Changing PixelPlanets type is one transition: preserve ID/name/salt/eligibility and generic controls; replace scene path, layer keys/defaults and palette schema; clear incompatible tuples and candidate selection; invalidate previews; retain the prior draft and palette for Undo. Selecting the same type is a no-op. Loading restores exact saved layers/settings rather than applying scene defaults.

Preview, save and tuple-acceptance work use generation/state guards so late asynchronous responses cannot replace a different draft. Scene/new/load transitions invalidate earlier tokens, including A-to-B-to-A. Backend acceptance also compares construction, palette, world seed and provenance with the completed job. Cancellation signals the actual renderer process through the capture layer.

The individual load chooser requires explicit confirmation; choosing a row does not load. Dirty replacement asks for discard, and cancel leaves the draft intact. Optional samples are checksum-verified and shown only when their recipe/seed/provenance match. They do not freeze runtime appearance.

The desktop orb column is 260 pixels. Universe settings display four separate size fieldsets and Minimum/Maximum count labels. [web/settings.js](web/settings.js) retains original data paths, including numeric array indices; it clones settings and writes edited scalar values back to those paths. The visual grouping requires no data migration.

Palette-wide HSV sliders are browser working state only. Hue adds -180 to 180 degrees; saturation/value add -100 to 100 percentage points with clamping. Each adjustment is calculated from a baseline RGB snapshot, including hidden-layer slots, while alpha stays unchanged. The resulting normal color fields feed the existing RGBA save/preview path. `fillPalette` resets the sliders and baseline on load, scene changes and upstream-color reset. Manual RGB edits rebase all adjustments; alpha-only edits do not. No HSV fields enter colors, orb recipes, revisions or exports. Existing tuple references remain immutable.

## Geometry and size semantics

Generation presets contain exactly `generator_version`, `universe_size`, `planets`, `moons`, `small_systems`, and `placement`. Only the current version (`universe-v3`) is accepted. Recipe generation has one settings module and one layout implementation, without historical replay or version-upgrade paths. Seed and batch output count are run inputs. Older presets are excluded from the selector without modifying authored files; create new settings from Default. The current protected Default uses ID `482b4b9e123f5a6a84134657b2dc06d8`.

[README.md](README.md#configure-the-universe) lists the agreed compositions and abundance ranges. `universe_settings.py` owns those tables and fixed physical dimensions. Tier dimensions (sun / planet / moon) remain 10000/1800/360, 5000/1400/280, 3500/900/180, and 2000/550/110 for ultra-large through small. Each tier defines nine fixed planet lanes and four fixed moon lanes. Lane spacing includes the full possible moon envelope. Each planet's envelope includes only its actual moons (or its own radius if moonless). The system radius equals the last occupied planet's fixed orbital radius plus its actual envelope and existing tier padding. Empty lanes do not contribute. The settings-derived maximum radius is a capacity ceiling used for the map budget, never the system's actual border.

Map dimensions derive from versioned footprint/capacity budgets, independently of local `config.json`. The small-system abundance range provides a mandatory minimum and a sampled target. Systems are placed in descending tier order. Deterministic retries attempt that target before reducing only small-system count; they never cross its minimum or modify larger-system counts, body dimensions, orbits or clearance.

Clustered placement uses a single connected compound for Small/Medium universes and four separated compounds for Large. The current implementation restores the pre-rework strategy with integer/hash arithmetic: shuffled anchor quadrants and random positions, balanced shuffled medium assignment, independently random small assignment, variable neighbor gaps, directional shape variation, compact-pocket preference and a seeded choice among top candidate positions. Only anchors have quadrant restrictions; members may grow across axes. Inter-cluster clearance and within-cluster connectivity remain mandatory. Tier pair clearances are enforced: medium/large 14,000 and large/large 36,000 world units, treating ultra-large as large and taking the maximum with the base intra/inter-cluster gap. Medium/large neighbor candidates allow gaps up to 24,000. Small systems attach directly to a feasible medium in their own cluster, preferring the nearest by envelope clearance, with large/ultra-large fallback only when medium placement fails. They prefer a 3,500-7,500 border gap, allowing bounded overflow up to 24,000 when close slots are blocked, and record `attraction_parent_id`; no small-to-small attraction is allowed. Isolated placement enforces pair clearances without attraction. Isolated placement chooses the candidate with greatest minimum envelope clearance from already placed systems. Integer arithmetic, squared-distance comparisons, fixed candidate order and fixed attempt counts determine placement.

`universe_layout.py` uses a literal rational direction table with denominator 65; all orbit radii are multiples of 65. Thus every body has integer coordinates exactly on its circular orbital lane, with no runtime trigonometry. Orientation uses literal millidegree angles and nearest-direction dot products. Sampling hashes UTF-8 `{generator_version}\n{seed}\n{label}\n{counter}`, takes the first eight digest bytes as an unsigned big-endian integer, and uses rejection sampling. A game port must preserve these tables, labels, ordering and arithmetic. Golden universe-hash tests protect current deterministic behavior; historical versions are unsupported.

The legacy `layout.py` and `generate.py` entry points retain historical geometry for old tooling/tests. New recipe generation uses `universe_generation.build_universe`, `universe_layout`, and `universe_settings` exclusively for universe data.

## Deterministic selection and rendering

Canonical JSON uses sorted object keys, compact separators and rejects nonfinite numbers. Hashes use SHA-256. The existing encoding and version tags are compatibility contracts; changing them requires deliberate versioning.

Surface seed policy is `shared-preset-sha256-v1`:

```text
digest = SHA256(canonical_json([policy, world_seed, orb_preset_id, seed_salt]))
surface_seed = integer(digest) % (2**31 - 1) + 1
```

One resolved surface seed is shared by a semantic orb throughout one world across frames, colors, roles and sizes. There is no extra per-body surface variation draw.

For each body, [orb_model.py](orb_model.py) selects:

1. Eligible orbs matching role AND size in the pinned collection, sorted by semantic ID; restrict to those with the lowest usage count in this scope, then choose uniformly using world seed, a constant zero selection-stream index, and body ID.
2. That orb's unique tuples sorted by frame index and color identity; restrict to those with the lowest global usage count for this orb, then choose uniformly using the same keys plus orb ID.

Preset usage counts belong to the solar system for its sun and planets, and to each parent planet separately for its moons. The moon counts are independent of sun/planet choices and other planets' moons. Count semantic orb IDs, regardless of frame/color. Each matching preset must be used before repeats; choosing among the least-used candidates keeps later cycles balanced. A singleton pool can repeat immediately. Empty pools remain errors.

Tuple usage is global to one generation run, across every system, role, size and layout. Counts are independent per semantic orb ID and keyed by each unique `(frame_index, color_preset_id)` pair. Select uniformly among the chosen orb's least-used tuples, then increment that tuple's count. This exhausts all tuples before repeats and balances later cycles. Identical tuples in different orbs have separate counts; tuple counts never affect preset selection.

Within each independent universe, process systems by stable system ID, then each system's sun followed by planets by stable body ID and each planet's moons by stable body ID. Tuple counts reset for each universe. Batch generation runs seeds S through S+N-1 with the same pinned pair, so an output matches a standalone generation from its own triplet. Output index and batch history are never extra universe inputs.

Preset selection uses `selection_policy: scoped-exhaustion-sha256-v1`; tuple selection uses `tuple_selection_policy: global-tuple-exhaustion-sha256-v1`. Both fields are recorded in run inputs and manifests. The surface policy remains `shared-preset-sha256-v1`. Bounded draws retain the `choice-sha256-v1` counter stream with rejection sampling. Three equally used eligible orbs with 1, 2 and 9 tuples each receive first-stage probability 1/3. Do not flatten tuples, choose scene first, or weight by membership/tuple count. A changed world seed need not change every discrete choice. The new selection policies change new run identities and may change assignments; completed historical exports are preserved.

### Cache and texture reuse

[recipe_renderer.py](recipe_renderer.py) resolves recipe construction, exact colors and surface seed before hashing a source definition. The key includes frame index/phase, 4096 resolution, saved provenance and configured rendering method/driver. It excludes display labels, eligibility and unrelated tuple choices. Actual GPU/driver environment is recorded with captured sources, but is not itself a cache-key field; bit-identical rerenders require a compatible environment.

Selection happens before source preparation. Only distinct selected source IDs are captured. Sources are verified RGBA PNGs with checksums, dimensions, definition hashes and attribution. Missing sources require matching dependencies. GPU work is serialized by a process-local lock.

```text
output_pixels = round(4096 * body_diameter_world / largest_configured_sun_diameter)
derivative_id = SHA256([source_id, source_checksum, output_pixels, resize_version])
```

The resize version includes Pillow and the RGBA Lanczos implementation tag. Changing body diameters can create new derivatives without recapturing unchanged originals. Equal source/pixel combinations share a derivative even across roles or sizes. The reuse unit is therefore selected frame/color tuple and resolved source plus output pixel dimension, not simply orb name plus size label.

The export pipeline already reuses prepared images across bodies. A future game loader can share the exported texture resources, but a C# runtime texture cache is not implemented by this prototype.

## Export and provenance

Generation admission pins the saved input pair. Omitted CLI revisions resolve once from current headers. Explicit missing revisions fail; they are not replaced with another selection. UI/API seeds use the JavaScript-safe nonnegative integer range; the recipe CLI uses the same range. Output counts are 1-20, and the entire seed range is checked before any output is generated.

Completed run IDs use the first 16 hex characters of the full input hash with full-input collision checking. A staging directory is renamed into the completed destination only after outputs and checksums are ready. Cancelled/failed worlds are not published as complete. Implementation fingerprints can change run IDs after source-code edits even when selections would be identical.

New completed manifests record UTC `completed_at` outside the deterministic inputs. Verified export reuse preserves that timestamp. `/api/exports` normalizes completion times to UTC and lists newest first; historical or invalid timestamps fall back to the manifest file's modification time without rewriting it. The Completed world dropdown displays local date/time alongside the run hash and retains an existing selection on refresh.

Exports own portable `universe.json`, `inputs.json`, `recipes.json`, source PNGs/metadata, derivative PNGs, `layouts/layout_01/{layout.json,map.png,screen.png}`, `overview.png`, `orb_catalogue.png`, attribution and `manifest.json`. Selected recipes include owned member pins where available. Bodies retain orb identity/name/revisions, tuple/frame/color references, resolved surface seed, source ID/checksum and derivative ID/checksum. Existing completed exports are checksum-verified before reuse and can be viewed without Godot or the authoring libraries. `universe.json` embeds the full collection snapshot, simplified settings and world seed plus geometry/appearance selections before raster IDs/checksums are attached. Its `universe_sha256` is independent of local renderer caches, timestamps and image-library versions; image export identities still track rendering dependencies. The future game consumes this portable contract, not machine-dependent map pixels.

## Modules and API map

| Module | Responsibility |
| --- | --- |
| `serve.py` | Local HTTP/UI routes, request admission, job state, cancellation and verified asset serving. |
| `web/app.js` | Draft/library/member workflow, asynchronous guards, coverage and run selection. |
| `web/settings.js`, `web/builder_help.js` | Data-preserving settings form and stable contextual help. |
| `orb_model.py` | Validation, coverage, orb/color identities, surface seeds and two-stage selection. |
| `recipe_service.py` | Libraries, defaults, normalization, member admission, save/load and extraction. |
| `recipe_store.py`, `preset_store.py` | Versioned envelopes, immutable files, current pointers and safe paths. |
| `recipe_previews.py` | Optional owned sample matching, copying, checksums and serving. |
| `recipe_renderer.py` | World recipe resolution, source/derivative caches and preview rendering. |
| `collection_renderer.py`, `godot_adapter/` | Isolated renderer setup, Godot capture, diagnostics and process cancellation. |
| `universe_settings.py`, `universe_layout.py`, `universe_generation.py` | Versioned choices, fixed integer geometry and portable triplet-only universe assembly. |
| `recipe_generate.py` | Pinned recipe-world generation, selected assets and export completion. |
| `layout.py`, `map_render.py` | Geometry/validation and map composition. |
| `generate.py` | CLI dispatcher, shared image/export helpers and retained format-one generation. |
| `convert_legacy.py` | Explicit conversion review and member extraction CLI. |
| `collection_store.py` | Legacy format-one authoring service; not the new recipe-library contract. |

Current recipe endpoints:

| Method/path | Purpose and main input |
| --- | --- |
| GET `/api/recipes/bootstrap` | Catalogue, libraries, defaults and renderer readiness. |
| GET `/api/recipes/orb/list` | Individual headers and revisions. |
| POST `/api/recipes/{orb,collection,universe}/load` | `{id, revision}`; revision may be omitted for current. |
| POST `/api/recipes/{orb,collection,universe}/save` | `{id?, name, content, save_as?}`; collection also sends source `revision`. |
| POST `/api/recipes/collection/member` | `{content, orb_id, revision, replace}`; returns a collection draft, does not save it. |
| POST `/api/recipes/orb/extract` | `{collection_id, collection_revision, orb_id, select_revision?}`. |
| POST `/api/recipes/preview` | `{orb, color, seed}`; queues nine candidate frames. |
| GET `/api/recipes/jobs/<id>` | Preview progress/results. |
| POST `/api/recipes/tuples/add` | `{job_id, orb, color, seed, frames}`; validates current recipe and returns updated tuples. |
| POST `/api/recipes/generate` | Collection/universe IDs and revisions plus `seed` and optional `output_count`; validates the batch range and returns admitted pair/count. |
| POST `/api/recipes/cancel` | `{job_id}` cancels preview; `{}` cancels universe generation. |
| GET `/api/status`, `/api/exports` | Generation state/log and completed export gallery. |

POST requests require JSON and `X-Universe-Request: 1`, and are limited to 128 KiB. Host/origin checks restrict access to the local server. Safe-path and manifest/checksum checks protect image serving. Static browser modules need explicit allowlisted routes. These are local tooling APIs, not the game's array-only network protocol.

## Historical data and extraction

Read historical version-two collections directly; valid self-contained collections can generate without extraction. Extract a specific saved member into the individual library:

```powershell
python tools/universe_poc/convert_legacy.py --extract-collection COLLECTION_ID --revision REVISION --orb ORB_ID
```

Extraction preserves semantic ID and salt and leaves source history unchanged. Identical revisions are reused. Conflicting revisions are installed without changing an existing current pointer; choose the revision explicitly or add `--select-revision` to make that change deliberately. Empty historical members require `--review draft.json` for unpublished recovery and cannot enter the library until valid.

Format-one conversion remains explicit:

```powershell
python tools/universe_poc/convert_legacy.py --preset LEGACY_ID --revision REVISION --review conversion.json
# Review names, salts, eligibility and the new world-seeded behavior.
python tools/universe_poc/convert_legacy.py --review conversion.json --publish
```

Conversion conservatively separates incompatible constructions and role/size cells, converts frame numbering and canonicalizes colors. It does not promise old world pixels or silently expand eligibility. Conversion publishes separate collection/universe entries; individual extraction can follow.

Cleanup is not part of startup or migration. Keep authored libraries and completed exports when they are needed; caches/workspace data can be regenerated with compatible dependencies. No automated cleanup should infer that current user work is disposable.

## Verification and change checklist

Run from `tools/universe_poc`:

```powershell
python -m unittest discover -v
node --check web/app.js
node --check web/settings.js
python verify_browser.py
python verify_browser.py --demo
python verify_recipe_pipeline.py
```

Unit/integration tests cover geometry, sampling invariance, all eligibility subsets, invalid publication, member pins, history, extraction, portability, caches, cancellation, protected defaults and HTTP boundaries. Browser verification requires Playwright and Microsoft Edge; renderer checks require the configured Godot/PixelPlanets installation. `--demo` checks authoring through export. The pipeline verifier checks cold/warm paths, alternate placement and changed seeds.

Recorded implementation validation: 105 tests passed, real browser/GPU workflow passed, and the focused nine-test member suite passed after the historical-empty-member admission adjustment. Size-fieldset regrouping was separately checked for identical unedited round trip, isolated endpoint edits, the then-readonly anchor counts and 390-pixel layout. Those historical checks predate configurable anchors and do not verify that change. These are dated observations, not a promise that future changes pass automatically.

Real verification captures used 4096-square sources and one-layout maps at scale divisor 50. They do not establish full default three-layout/divisor-10 performance. See [PERFORMANCE.md](PERFORMANCE.md) for timings and evidence locations; ignored diagnostics are local artifacts and may not exist in another checkout.

When changing code, preserve the relevant boundaries: version hash/seed changes deliberately; never advance pins from orb edits; retain exact RGBA/layers on load; reject stale previews; validate new members before publication; keep old manifests readable; keep geometry clearances and fixed-size semantics unless explicitly changing them. Update this reference and the focused regression checks when those contracts change.
