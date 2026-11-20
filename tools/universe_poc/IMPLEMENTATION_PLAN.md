# Update plan: named orb presets and independent universe presets

Status: specification review and implementation plan only. The application has not yet been changed to this model. This plan supersedes the previous flat accepted-image pools, combined appearance/settings presets, and prohibition on GPU work during universe generation. Keep the existing quadrant geometry, layer controls, nine-frame semantics, licensing, and locality protections unless explicitly changed below.

## 1. Verified requirements and decisions

The requested model is consistent when the following entities and rules are distinguished:

| Entity | Responsibility |
| --- | --- |
| PixelPlanets type | The scene used to construct an orb, e.g. Terran Dry or Gas Giant 1. This is different from a size-type. |
| Size-type | One of `ultra_large`, `large`, `medium`, `small`. The UI may call these size categories. |
| Body role | Sun, Planet, or Moon; internal values remain `suns`, `planets`, `moons`. |
| Color preset | A named, saved palette with exact RGBA slots compatible with the orb's scene. |
| Orb preset | A named construction recipe, nonempty role and size eligibility sets, and a nonempty set of unique `(frame_index, color_preset)` tuples. |
| Orb preset collection | A named, revisioned collection of orb presets, including their construction data and color definitions. Saved separately from universe settings. |
| Universe generation preset | A named, revisioned set of world geometry, population, body-diameter, orbit, and export settings. Contains no orb recipes or collection membership. |
| Universe generation preset collection | The library of available named universe generation presets, including `Default`. The run form selects one preset from this library. |
| Generation request | One saved orb collection revision, one saved universe preset revision, and a world seed. |

Confirmed by the user: changing the world seed changes **both procedural surfaces and selection**, not just the selection of fixed saved images. Construction recipes are therefore authoritative; preview PNGs are illustrative samples, not the source of all future worlds.

Required behavior:

- Replace the user-facing **Draft collection** panel with an **Orb preset** editor. Internal unsaved drafts may still exist for safe editing, but individual role/size image entries are no longer the authored sampling unit.
- An orb preset has a required name, 1..4 selected size-types, and 1..3 selected body roles, subject to scene compatibility.
- Eligibility applies to the entire orb preset and every tuple inside it. Tuples have no separate role or size flags.
- For each requested `(role, size)`, select a matching orb preset uniformly, then select one of that preset's tuples uniformly, with replacement.
- Duplicate tuples within an orb preset are forbidden.
- A collection is valid only if every one of the **12 role x size combinations** has at least one eligible, valid, nonempty orb preset.
- Save/load orb collections separately from universe generation presets. Generation requires a valid saved collection and valid saved universe settings.
- Provide named defaults and two named dropdowns: **Orb preset collection** and **Universe generation preset**, plus **World seed**.
- Preserve semantic orb identity in generated output so future mechanics can distinguish a Desert orb from another orb, regardless of its size or role.

### Explicit implementation assumptions

These fill gaps in the wording rather than expanding the requested feature:

1. Each orb preset uses one base PixelPlanets scene and one set of layer, lighting, rotation, and dither settings. Only frame and color preset vary inside its tuples. Different base constructions require different orb presets.
2. A collection stores each orb preset once by stable identity and pins its revision. Multiple memberships of the same identity cannot increase selection weight. Two genuinely different orb presets remain distinct even if their constructions happen to look alike.
3. The phrase "universe generation preset collection" means a library of named settings presets, not a third user-selected container. Two dropdowns select an orb collection and a single universe settings preset.
4. A color preset is a saved palette definition compatible with one scene's editable slots, not an unrestricted whole-orb recipe. The collection owns the exact referenced definitions.
5. Keep the existing scene/role compatibility table. "Maximum all roles" is possible for Gas Giant 1; it does not implicitly make Star a planet or every planet type a sun.

The user reiterated the two-stage selection protocol when asked about repeated uses. The planning interpretation is therefore: derive one surface seed per orb preset per world and reuse it across all uses of that preset in the world. The same preset and tuple produce the same original pixels wherever selected. Do not introduce an additional per-body surface-variation draw after tuple selection. This surface-sharing rule is an implementation interpretation of that response; world-seeded construction and preset-then-tuple selection were explicitly confirmed.

## 2. Construction model and saved identities

### Orb preset

Store:

- Stable `orb_preset_id`, required display `name`, immutable construction revision/content hash, and model version.
- Nonempty, duplicate-free `body_roles` and `size_types` sets.
- One `scene_type` and its validated scene identifier.
- Exact layer visibility, base orientation, lighting origin, dither, source resolution fixed at 4096, and relevant renderer settings.
- Versioned seed-derivation policy and a saved per-preset seed salt. The final surface seed comes from the world seed; an authoring preview seed is not a fixed runtime asset seed.
- A nonempty array of unique tuples referencing immutable color definitions.
- Upstream scene/shader fingerprint, adapter fingerprint, renderer/engine identity, and any construction schema/version needed to reproduce the recipe.

A tuple stores `frame_index` and immutable `color_preset_id`/content reference. Store frame indices as integers `0..8`; show **Frame 1..9** in the UI. The capture phase is always `frame_index / 9`. Preserve the original frame index even if only a subset of frames is selected.

A color definition stores a human-readable name, stable content identity, compatible scene/slot schema, exact RGBA values including alpha, and its own format version. Renaming a palette is not a change to its colors. Editing colors creates a new immutable definition; existing saved tuples keep their original references.

Uniqueness key inside one orb preset:

```text
(frame_index, canonical_color_content_id)
```

Canonicalize the scene-compatible slot definition and exact color values. Identical palettes under different labels resolve to the same color identity, preventing aliases from duplicating tuple weight. Adding an existing tuple returns a clear duplicate result and leaves the tuple count unchanged. Different frames with the same color, or the same frame with different colors, are allowed. The same tuple may occur in different orb presets.

Changes to scene/layers/base construction create a new preset revision and invalidate its previews. Changing a scene requires compatible color definitions and an explicit tuple review; do not silently reinterpret old palette slots. Draft edits never modify saved revisions.

### Semantic identity

For example:

```text
name: Desert
scene_type: terran_dry
body_roles: [planets, moons]
size_types: [ultra_large, large, medium, small]
tuples: [(0, sand_palette), (3, sand_palette), (6, ochre_palette)]
```

The generator may use Desert for any planet or moon size. It cannot use it for a sun. This single preset covers eight of twelve combinations; it does not make a complete collection by itself.

Generated bodies retain the orb preset ID and pinned revision, its display name snapshot, tuple identity, frame index, color identity, resolved surface seed, and resolved image checksum. Future mechanics should reference the stable preset identity rather than a mutable display name. This update only preserves that information; it does not implement gameplay mechanics or change game-network payloads.

## 3. Eligibility, collection validity, and selection

Keep these scene compatibility rules:

| Role | Allowed PixelPlanets types |
| --- | --- |
| Suns | Gas Giant 1, Star |
| Planets | Terran Wet, Terran Dry, Islands, No Atmosphere, Gas Giant 1, Gas Giant 2, Ice, Lava |
| Moons | All planet types above, plus Asteroid |

Black Hole and Galaxy remain excluded. Role checkboxes are constrained by the selected scene. A saved preset specifying an incompatible role fails validation; do not silently drop that role.

A preset with roles `{planets, moons}` and sizes `{large, small}` qualifies for all four combinations in that Cartesian product. It does not support arbitrary per-role size exceptions. Such exceptions require separate presets unless the specification is extended later.

Build and display a 3-by-4 coverage matrix. A cell is covered only by a valid orb preset that includes both the row's role and the column's size and has at least one valid tuple. An empty tuple list, unknown palette reference, incompatible scene, or malformed layer recipe cannot count toward coverage. Any malformed member makes the collection structurally invalid; never silently omit it during generation.

Merely mentioning all roles and all sizes in separate presets is insufficient. For example, one preset for small suns and another for large planets does not cover large suns. Unlike the old implementation, **all twelve cells are required even when the selected universe settings currently disable some populations**. Collection validity is independent of a particular universe preset.

Incomplete collections may be saved as work in progress and loaded for editing, but are clearly marked invalid and cannot start generation. Unsaved edits cannot be used by an active generation job.

Expose a lookup that returns all eligible orb presets for the requested body role and size-type. Generation then performs the two random choices; the lookup itself does not pick a tuple. Selection for a body is:

```text
eligible = presets whose roles contain requested_role
                   and whose sizes contain requested_size
sort eligible by stable orb_preset_id
selected_preset = uniform seeded choice(eligible)
selected_tuple = uniform seeded choice(sorted unique tuples of selected_preset)
```

Use separate deterministic streams for preset selection and tuple selection, keyed by the world seed, stable layout index and stable body ID. Include a versioned stream label and the selected preset ID for tuple selection. Do not seed these streams with the complete run-manifest hash: display-name edits change that hash but must not change selection. Do not select a PixelPlanets type first, flatten all tuples across presets, or weight a preset by the number of tuples or eligibility flags it contains.

If three presets match a large sun request, each receives probability `1/3`. If they contain 1, 2, and 9 tuples respectively, individual tuple probabilities are `1/3`, `1/6`, and `1/27`. Adding tuples increases variety within that preset but does not increase its chance of being selected.

Order in the editor, directory enumeration, timestamps, and Python's randomized `hash()` must not affect selection. Duplicate collection references are rejected. With replacement means repeated choices are valid, not an error.

## 4. World-seeded construction and deterministic rendering

The old zero-GPU universe rule is superseded by the user's explicit confirmation. The new pipeline resolves recipes and renders missing world-specific source images before map assembly. It still renders only authored tuples; generation cannot invent new palettes, frames, types, layers, or presets.

Proposed seed rule for shared surfaces:

```text
surface_seed = stable_hash(seed_policy_version,
                           world_seed,
                           orb_preset_id,
                           saved_seed_salt) mapped to the supported engine seed range
```

Under this proposal:

- All frames/color variants within an orb preset share its world-specific surface seed.
- Changing color or phase changes only that tuple's appearance, not the surface seed.
- Body role, size, UI position, display name, and selection order do not affect the surface seed.
- Repeated uses of the same preset/tuple share one 4096 original; each role/size gets the appropriate derivative.
- Multiple layouts within one request share the same world-specific surface definitions, while layout-derived streams choose their presets/tuples and geometry independently.
- A new world seed changes seed inputs to both surface construction and selection. This is not a mathematical guarantee that every visible pixel or every selection differs for every pair of seeds.

Per-body surface variations are outside this update: stable body IDs seed selection, not a third procedural variation after the tuple is chosen. Record the shared-per-preset surface policy/version in the collection and export. Do not let cache availability alter either selection or construction.

The authoring preview has an explicit **Preview world seed**. It exercises the same derivation rule and shows nine phases for the selected preset/color combination. It is labelled as an example for that seed. Saving tuples stores construction instructions and references, not a promise that those exact preview pixels occur in every world. The editable saved seed salt provides an explicit way to alter an orb preset's procedural construction without changing its semantic ID.

Specify the stable-hash encoding and supported seed range, and use a versioned PRNG with unbiased bounded choices; do not depend on unspecified host-language hash behavior. For repeatable generation, pin both input revisions, seed-policy version, generator version, renderer adapter, upstream source fingerprint, engine version, resize implementation, and image/font dependencies. Record rendering backend and GPU/driver provenance as well; bit-identical GPU re-renders require a verified compatible rendering environment, while completed exports retain their actual images and checksums. Store resolved seeds and selected references in each layout/export.

Changing palettes/eligibility must not alter the independent geometry streams. Adding extra layouts preserves earlier layout seeds, body identities, and selections. Display-only renames must not reseed an orb. Shader/engine upgrades require an explicit new renderer compatibility version or collection revision; never silently claim equivalent pixels under a changed runtime.

## 5. Rendering, derivatives, and portable data

Separate three concerns:

1. **Authored recipe data:** orb collection revisions, palette definitions, construction settings, and provenance. These remain usable without draft/cache folders.
2. **Preview and reusable image data:** thumbnails and optional retained sample originals, plus disposable world-specific capture/derivative caches.
3. **Completed world output:** exact selected recipes, resolved seeds, generated source/derivative references and checksums, layout JSON, and map images needed to retain that world independently of later edits.

Orb collections store size eligibility by category name, not world diameters. World diameters belong to the chosen universe settings preset. For every selected tuple, prepare role/size derivatives using:

```text
final_pixels = round(4096 * selected_body_world_diameter / largest_sun_world_diameter)
```

All original captures are 4096 square. Derive smaller outputs directly from the original; retain alpha, palette slots, layer visibility and existing light-orientation behavior. Size eligibility alone does not require another GPU capture. The same source may be reused across roles, while derivatives are keyed by actual dimensions and resize recipe.

Changing body diameters creates different prepared derivatives for that universe profile; it must not make the independent orb collection dirty or mutate its revisions. This replaces the old requirement to rebuild size-specific collection assets before saving a combined preset.

Capture-cache identity includes resolved construction, layers, exact colors, phase, resolved surface seed, source resolution, and renderer/upstream/engine fingerprints. It does not rely on display names or timestamps. Verify cache files before reuse. Source identity and derivative identity remain separate.

On a new world seed, missing renders require a compatible local Godot/PixelPlanets installation. If exact cached sources and required provenance are available, reuse is allowed. Missing dependencies fail clearly before starting unavailable work. Completed exports remain viewable without Godot. Unlike the previous fixed-image model, copying an authored collection alone does not guarantee offline generation of arbitrary new seeds; it preserves all authored instructions and identifies the renderer dependencies required to construct them.

Resolve selected presets/tuples first, then render only distinct needed combinations. Keep authoring's nine-frame inspection workflow, but remove the renderer's assumption that every runtime request must capture all nine frames. Reuse a cleared SubViewport, serialize GPU work, process one source at a time, and keep bounded map-display sprite caches. Do not materialize all combinations across every preset, palette, frame, role, and size by default.

Progress distinguishes validation, layout/selection, source preparation, derivatives, and map export. Cancellation stops the actual renderer process and never publishes a partial world as complete or modifies authored collections. Diagnostics record render count, cache hits, preparation time, layout time, map time, retries, and peak memory separately.

## 6. Independent storage and revisions

Introduce a new model version rather than interpreting current format-1 manifests as orb collections. Reuse canonical JSON, checksums, safe opaque IDs, immutable file installation, and atomic revision publication where practical.

Proposed local structure:

```text
tools/universe_poc/
  orb_collections/<collection-id>/
    collection.json                    # name, identity, current revision
    revisions/<revision-id>.json        # exact orb/color membership and definitions
    previews/                          # owned sample images, with preview seeds
    attribution/LICENSE.PixelPlanets
  universe_presets/<preset-id>/
    preset.json                        # name, identity, current revision
    revisions/<revision-id>.json        # geometry/population/orbits/export settings
  defaults/
    orb_collection.json                # complete named Default recipe collection
    universe_presets.json              # library containing named Default settings
  workspace/
    orb_drafts/<draft-id>/
    universe_drafts/<draft-id>/
    renderer/<renderer-fingerprint>/
  cache/
    orb_sources/<source-id>/
    orb_derivatives/<derivative-id>/
  exports/<short-run-id>/
    inputs.json                        # both IDs/revisions, seed, versions
    manifest.json                      # full fingerprints and output checksums
    recipes.json                       # selected construction/palette snapshots
    assets/                            # owned world-specific images
    overview.png
    orb_catalogue.png
    layouts/layout_01/{layout.json,map.png,screen.png}
  diagnostics/{collection_jobs,universe_jobs}/
```

The run ID is a safe short prefix of a hash over both input revisions, world seed, generator and construction/rendering versions, with full-hash collision checks. Avoid deeply nested full revision hashes on Windows. This changes the old export path because two independent inputs now define a world.

Each orb collection must own the complete recipe and color data for every pinned member. It must not require another collection's directory, a draft, or a global mutable color library. Copying its directory preserves its authored meaning. A universe preset directory is independently portable and contains no mandatory reference to a particular orb collection; compatibility is checked on the selected pair at generation time.

Save As preserves semantic orb IDs when making an independent copy of a collection; creating a genuinely new orb preset assigns a new identity. A collection cannot contain two revisions of the same semantic orb ID at once. Old revisions retain their original membership. Color edits, preset edits, removal, and rename publish new revisions without rewriting history.

Engine executable paths, local PixelPlanets paths, job timeouts, and local service settings remain application configuration, not portable universe geometry settings. The world seed is a run input; a stored suggested seed may initialize the form but must not obscure the submitted seed.

## 7. Editor and generation workflow

### Orb preset editor

- Select/create a named orb collection; show its validity matrix and save/load/revision actions.
- Select/create/name an orb preset within it, e.g. **Desert**.
- Show multi-select **Body roles** and **Size-types** checkboxes on the preset, with nonempty-set validation and scene compatibility.
- Show PixelPlanets type, layer checkboxes, orientation/lighting where supported, dither, seed salt, and preview world seed.
- Select/create/name a compatible color preset; retain exact editable RGBA slots, including hidden-layer colors.
- Generate/inspect nine candidate frames for the selected color preset and preview seed.
- **Add selected tuples** adds `(frame_index, color_preset)` pairs. Display a tuple list with frame label, color name, preview and removal. It is no longer a list of separate assets per role and size.
- Prevent duplicates in the UI and backend. Changing preview construction marks thumbnails stale; accepting a preview from a different recipe is forbidden.
- Show the preset's eligibility once, applying to every tuple. Adding/removing a role or size does not clone tuples or increase sampling weight.
- Saving an orb collection never saves or overwrites universe settings. Invalid drafts may be saved, with missing cells and errors visible.

### Universe settings library

- Separate editor/save/load/revision controls for named universe generation presets.
- Retain world dimensions, the four-quadrant anchor scheme, population/body sizes, orbital settings, placement settings, layout count, and map overlays/export controls.
- Saving these settings never alters an orb preset collection, its tuples, or color definitions.

### Universe generator

Provide two required dropdowns displaying human-readable names:

1. **Orb preset collection**, initially `Default`.
2. **Universe generation preset**, initially `Default`.

Show selected revisions, world seed, collection coverage, and pair/dependency readiness. Invalid collections remain selectable for inspection if useful, but **Generate universe** stays disabled until a saved valid pair is selected. Check again on the backend. Deleted or changed selections require refresh/reselection rather than silently substituting a different preset.

The UI submits both explicit revision IDs shown in the selectors. Pin those exact revisions throughout the job; never silently substitute a newer current revision. If the CLI/API permits omitted revision IDs, resolve each once at job admission and return the resolved pair before work starts. Subsequent editor changes cannot alter the job. Exports display both names, both pinned revisions, and the world seed.

Keep keyboard access, responsive layout, lazy thumbnails, progress/cancellation, and hover/focus help explaining defaults, limits, units and dependent constraints. Static routes must serve any added browser modules. Preserve localhost origin/host checks, bounded metadata JSON requests, and manifest-owned asset serving.

## 8. Defaults

Ship a reproducible, versioned **Default** orb collection with real usable construction recipes, palettes, layers, and nonempty tuple sets. A minimal understandable starter can contain:

| Orb preset | Scene | Roles | Sizes | Suggested tuples |
| --- | --- | --- | --- | --- |
| Default Sun | Star | Sun | All four | Frames 1, 4, 7 with a named upstream-default star palette |
| Desert | Terran Dry | Planet, Moon | All four | Frames 1, 4, 7 with a named sand palette |

This covers all twelve cells. Validate actual defaults, not just a claimed validity flag. Gas Giant 1 may be included as an additional all-role preset; it is not necessary to inflate the starter catalogue. Author and visually verify supplied palettes and sample previews rather than claiming unrendered placeholders are approved examples.

Ship a universe settings library containing **Default**, based on the working current defaults: 192,000 x 108,000 world; 1 ultra-large, 3 large, 6 medium and 12 small systems; 3,500 internal gap; 8,000 inter-cluster gap; existing orbital and body dimensions, and the currently tested placement budgets. Keep one shuffled big-star anchor in each quadrant and retain real-envelope clearance and local-connectivity validation. No center-anchored ultra-large system, faction simulation, or mandatory travel lanes are introduced.

Install bundled defaults only when absent, using stable bundled identities/versioning. Never replace user-edited defaults or silently overwrite a saved revision on startup. Named user copies are separate from bundled source defaults.

## 9. Changes to the current implementation

| Area | Required update |
| --- | --- |
| `collection_catalogue.py` | Retain scene/layer and role compatibility; introduce full 12-cell recipe coverage independent of universe population settings. |
| `collection_store.py` | Replace flat accepted-entry authoring with orb presets, color definitions, tuple uniqueness and collection revisions. Separate universe settings storage. |
| `preset_store.py` | Reuse immutable storage primitives, with distinct versioned manifest types and validation for the two libraries. |
| `collection_renderer.py` | Resolve world-seeded construction and cache exact selected tuples; support requested-frame runtime preparation as well as nine-frame authoring previews. |
| `godot_adapter/render_sprites.gd` | Keep source resolution, layer visibility, phase order and cancellation compatibility; process arbitrary validated selected-frame requests. |
| `generate.py` | Replace flat pools with two-stage selection, pin two revisions, derive surface seeds, prepare missing assets, and export semantic orb identities. |
| `layout.py` | Preserve geometry behavior and stable body IDs; keep appearance/recipe decisions outside geometry generation. |
| `map_render.py` | Consume prepared world assets while preserving lighting correction, alpha and bounded image caches. |
| `serve.py` | Separate collection/universe library APIs, tuple editing, preview/preparation jobs, combined readiness, and two-input generation requests. |
| Browser modules | Replace Draft collection with the orb preset/tuple editor; add independent library save/load controls and two named run dropdowns. |
| Tests/docs | Replace obsolete no-GPU and flat-pool assertions; retain geometry, provenance, cancellation, portability and locality regression coverage. |

## 10. Migration and implementation sequence

This request authorizes writing this update plan, not implementing it or deleting data. The existing app remains on the previous model until the update is undertaken.

1. **Lock the schema contract.** Encode the explicit requirements and stated interpretations above: shared-per-preset world surfaces, two-stage selection, names/identities, frame indexing, color identity, and two named run dropdowns.
2. **Implement domain models and validation.** Add orb/color/tuple structures, role/size sets, semantic IDs, exact tuple uniqueness, and the 12-cell matrix. Test the data model independently of Godot.
3. **Split persistence.** Create independent revisioned orb collections and universe settings libraries; implement list/load/save/Save As and draft editing with atomic publication.
4. **Implement deterministic selection and seed resolution.** Test equal preset probability independent of tuple counts, stable per-body choice streams, and the selected surface policy before introducing GPU work.
5. **Adapt rendering and preparation.** Share a recipe resolver between preview and runtime; add selected-frame rendering, source/derivative caches, dependency validation, cancellation, and diagnostics.
6. **Build the new authoring UI.** Add named presets, role/size checkboxes, color presets, unique tuples, coverage, and independent saves. Keep safe draft behavior while replacing the old flat-image presentation.
7. **Integrate generator and defaults.** Add both selectors, pinned run inputs, invalid-pair handling, bundled defaults, semantic output metadata and atomic completed exports.
8. **Offer explicit legacy conversion.** Preserve existing format-1 preset directories and exports. Extract their geometry into named universe presets. Group appearance recipes by compatible scene/layers/base construction, map old frame numbers to zero-based indices, and deduplicate tuple/color references. Union roles/sizes only when their resulting Cartesian-product eligibility is intended; split groups otherwise. Require users to name semantic groups and choose seed salts where old fixed seeds differ. Show missing coverage and changed world-seeded behavior. Never pretend conversion preserves old world pixels or overwrite historical revisions.
9. **Verify and document.** Exercise defaults and a custom Desert example through the UI, produce new seeded worlds, measure cache/memory/capture behavior, update docs, then remove superseded code paths once their replacements pass.

Legacy `runs/` cleanup is separate from this migration and must not block it. No new cleanup is requested here. Preserve current uncommitted work, Godot/C# game code, upstream assets and attribution.

## 11. Acceptance criteria

- Orb presets require a name, 1..4 sizes, 1..3 compatible roles, and at least one tuple to be valid. Eligibility is preset-wide, not duplicated on tuples.
- Exact duplicate tuples are rejected; identical palette aliases cannot create duplicate sampling weight. Different frames/colors remain valid distinct tuples.
- Collection validity checks all twelve role/size cells, including cases where every role and size appears somewhere but a specific pair is missing. Disabled universe populations do not relax it.
- Three eligible presets receive equal first-stage probability regardless of tuple counts. Unit tests verify two-stage decisions; a reproducible distribution check detects accidental flat sampling without relying on a flaky random threshold.
- Same pinned inputs, world seed and versions reproduce geometry, selected semantic presets, tuples and resolved seeds regardless of list/file order. The chosen surface policy is tested explicitly.
- Changing the world seed drives new surface-seed inputs as well as selection; changing only display names or tuple order does not. Increasing layout count preserves previous layouts.
- Layer visibility, exact colors, base settings and frame phase survive save/load, copy, Save As and generation. Invalid color references, layers, or role/type masks fail clearly.
- Authoring previews use the same resolver as runtime. Old preview images cannot be added under changed construction settings. An accepted tuple is a recipe choice, not a frozen preview seed.
- One collection works with two universe profiles having different body diameters without modifying the collection. Correct derivatives are produced from 4096 sources; original captures are reused where the resolved recipe matches.
- Cold generation creates only needed images; a verified warm run reuses them. Missing/incompatible renderer dependencies give actionable errors. Completed exports remain viewable independently of renderer availability.
- Interrupted/cancelled jobs never publish complete exports or alter saved libraries. Corrupt caches cannot masquerade as valid output. Full checksums and input revisions are recorded.
- Bundled Default recipes cover all twelve cells and both Default selectors resolve on a clean setup. Existing user-edited defaults are not overwritten.
- Browser checks cover named collection/universe saves and loads, role/size multi-selection, palette/tuple editing, duplicate prevention, incomplete coverage, two dropdowns, revisions, seed changes, progress/cancellation, keyboard use and responsive views.
- Existing quadrant, orbit, map-boundary, connectivity, exact-population and gap tests continue to pass. Game code and upstream shader sources remain unchanged.

Deliverable: two independently saved named libraries, recipe-based orb presets with unique frame/color tuples and semantic identity, and a deterministic world-seeded generator that selects a matching preset first and a tuple second.
