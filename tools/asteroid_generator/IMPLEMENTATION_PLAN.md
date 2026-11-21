# Asteroid Workshop: automatic compound generation handoff

Original handoff: written 2026-11-21 before implementation. The initial compound
integration is now present; this document retains the broader acceptance targets.
It does not claim that every original acceptance criterion has been verified.

**Packing update:** the user's subsequent request to rotate finished triplets to
reduce empty atlas space supersedes the earlier requirement to reserve each L's
fourth cell and keep bounding rectangles separate. New exports pack occupied
cells with lossless rotation, and require masked extraction as described below.
Existing exports are not rewritten.

## 1. Scope and confirmed requirements

Implement these changes in `tools/asteroid_generator`:

1. Automatically generate compounds after a normal batch's atlas has been assembled.
2. Show normal and compound atlases in separate tabs in the existing web interface.
3. Combine source frames only when both their `asteroid_index` and their variant identity match.
4. Make the overlapping contours visibly softer over a wider region.
5. Increase the default overlap and expose an overlap setting before Generate is pressed.

The user explicitly confirmed **three doubles and two triples per `(asteroid_index, variant)` group**, not five compounds total per variant.

Earlier requirements remain in force:

- Treat each rotation frame as an independent source asteroid image. Compounds are static, not animations.
- Select three distinct source frame indices without replacement. Never repeat a source within one compound or fall back to duplicate selections.
- Use all three unique pairs for the three doubles. Make the two triples from the same three selected frames, using different L-shaped orientations.
- Keep at least one horizontal and one vertical double per group.
- For 64 x 64 source cells, doubles occupy 128 x 64 or 64 x 128. Triples occupy three cells of a 128 x 128 bounding rectangle; the fourth cell contains no pixels of that triple and may hold another compound in the packed atlas.
- Support existing square and rectangular source atlases without stretching components.
- Preserve normal generator behavior, original roughness handling, preset counts, attachment sizes, source shapes, names, colors, and normal atlas ordering.

This is an asset-authoring change. Do not alter Godot gameplay code or the separate Universe Workshop implementation plan in `tools/universe_poc/IMPLEMENTATION_PLAN.md`.

Preserve all existing batches, saved preset revisions, generated assets, and unrelated uncommitted work. Much of the current implementation is still uncommitted; do not reset files to HEAD as a starting point.

## 2. Original baseline and implementation map

| Location | Current behavior | Required change |
| --- | --- | --- |
| `compound_atlas.py::_make_compounds` | Pools frames across asteroid indices for each material ID; emits five compounds per material | Iterate individual asteroid indices within each material; emit five per group |
| `compound_atlas.py::build_compound_atlas` | Standalone, synchronous, atomic output publication; no cancellation/progress hooks | Reuse from the batch worker with cooperative cancellation, progress, and a frozen settings snapshot |
| `compound_packing.py::pack_compounds` | Packs occupied cells and rotates finished triples; retains the former rectangle layout as a fallback | Reuse this pure planner for compound admission limits and estimates |
| `compound_geometry.py::compose_frames` | Translates sources until opaque area overlap reaches the threshold; supports underfilled rectangular frames | Retain translation and visible-bounds fallback; increase default overlap through settings |
| `compound_geometry.py::_soften_seams` | Narrow edge mask; radius 1.5; exterior protection grows with radius | Separate seam width, blur radius, and blend strength; prevent stronger settings from erasing the seam mask |
| `serve.py::run_batch` | Marks the job completed immediately after normal atlas assembly | Publish normal readiness, then run compounds before marking the whole job completed |
| `serve.py::Handler.do_GET` | Serves only normal atlas PNG/JSON, gated on overall completion | Add a strict compound download route and per-artifact readiness checks |
| `web/app.js` | One atlas image, URL cache, zoom state, and completion-gated preview | Introduce two output tabs and independent preview state |
| `batch_config.py` | No compound settings or compound preflight | Validate and freeze compound settings; predict group counts and packing limits |

The original standalone overlap default was `0.12`, and the seam blur radius was `1.5` pixels; the integrated defaults are `0.25` and `3.0`. Source identity already prefers `material_id` over the display `variant`; retain that distinction.

## 3. Source grouping, selection, and output counts

Use `(material_id, asteroid_index)` as the internal group key. For legacy source atlases without `material_id`, use `(variant, asteroid_index)`.

- Require consistent display variant and source family within each group.
- Different material IDs must remain separate even if they share an export name or Blender source family.
- Sort source frame indices, then select three using a deterministic group-local RNG seeded from the resolved compound seed, material identity, and asteroid index. Do not use Python's process-randomized `hash()`.
- Adding another group must not change the selections for existing groups.
- Each output's source references must have the group's asteroid index, the same material identity, and distinct frame indices.
- Reuse of the selected pool across the group's three unique pairs and two different triple layouts is intentional. The no-duplicate rule applies within the selection and individual compounds; it does not require twelve different frames for the five outputs.
- Keep stable group ordering: plain, ores, crystals; deterministic material ordering; ascending asteroid index; then the group's three doubles and two triples.

Let `G` be the number of source `(asteroid_index, material_id)` groups. Output counts are:

| Quantity | Count |
| --- | --- |
| Doubles | `3 * G` |
| Triples | `2 * G` |
| Static compound images | `5 * G` |
| Occupied cells | `12 * G` |
| Minimum occupied area before packing gaps | `12 * G` cells |
| Former rectangle reservation (comparison only) | `14 * G` cells |

Do not multiply compound counts by the source rotation-frame count. Those frames are selection candidates, not an output animation.

Example: two asteroid indices with plain plus two ores and three crystals have 12 groups. They produce 36 doubles and 24 triples: 60 static compound images.

## 4. Settings before generation

The user did not specify an exact increased overlap or blur amount. The following are implementation recommendations, to be checked visually on real outputs.

| Setting | Proposed default | Validation and UI |
| --- | --- | --- |
| `generate_compounds` | `true` for new web batches | Checkbox enabled by default; permits an explicit normal-only batch |
| `compound_overlap` | `0.25` | UI percentage, default 25%, range 1–50%, step 1%; API finite fraction 0.01–0.50 |
| `compound_seam_blur` | `3.0` | Advanced blur-radius control, 0–8, measured in reference pixels at a 64-pixel cell |
| `compound_seam_width` | `4.0` | Advanced seam-band half-width control, 1–8, in the same reference pixels |
| `compound_seed` | blank | Resolve once at submission; save the resolved integer and show it for reproducibility |
| `compound_columns` | `0` | Automatic packing by default; keep independent from normal atlas columns |

Use full blend strength in the central seam band as the proposed new default. Keep strength explicit in the compositor implementation and versioned metadata; a separate user-facing strength slider is not necessary for this change.

Add a Compounds section to the batch settings panel. Put the generation toggle and overlap control directly in that section; put blur and packing controls under its advanced options. Settings must be editable before Generate, included in Reset behavior, and restored when selecting a saved batch.

When compounds are enabled, require **at least three frames per rotation** before starting Blender. Explain that each asteroid index needs three distinct source frames. Do not increase frame count silently, borrow frames from another index, repeat frames, or silently skip groups. A user can explicitly disable compounds to keep generating normal batches with one or two frames.

Keep new web defaults separate from legacy-job loading: an old job without compound settings/results represents normal-only historical output. Merely opening it must not start compound generation or imply that compounds already exist.

## 5. Overlap semantics and stronger seam treatment

### Overlap

Retain the existing area-based definition:

`required_overlap_pixels = ceil(min(opaque_pixels_A, opaque_pixels_B) * compound_overlap)`

Opaque pixels use the current alpha threshold of 128. Each arm must meet this threshold against the pivot. This is a percentage of the smaller component's opaque area, **not** a percentage of movement distance or cell width.

Translate components until the requested overlap is reached. Preserve source scale, keep each designated cell occupied, and keep the missing L cell empty in the individual composite. Packing may later reuse that cell for a different compound. Retain the visible-bounds alignment fallback for padded rectangular sources.

If a requested overlap cannot be achieved for the selected sources while preserving the footprint, fail the compound stage with the exact group/layout identified. Do not silently reduce the overlap, reuse a source, or substitute another asteroid index. Explain that the user can lower overlap or choose another compound seed for a new batch.

### Seam blur

Increasing the current radius alone is insufficient: the current narrow seam mask is diluted by Gaussian blur, while exterior erosion grows with radius and can exclude the entire narrow join.

Implement a wider internal contact band instead:

1. Find component boundaries that lie inside another component's opaque region.
2. Dilate these internal boundaries by the configured seam half-width.
3. Use full blend coverage near the join, feathering only the band's edges.
4. Blur premultiplied RGB using the configured radius, then blend through this band. Avoid dark halos from transparent RGB.
5. Protect a small outer-silhouette ring independently of the blur radius. Do not grow exterior erosion in lockstep with stronger blur.
6. Restore the original composite alpha exactly. Pixels outside the seam band, including the missing L cell, must stay unchanged.

Scale reference radius and band width by `min(cell_width, cell_height) / 64`. For 64 x 128 and 128 x 64 cells the effective defaults remain radius 3 and half-width 4. For larger square cells, expand internal validation limits to permit the resulting effective pixel radii; do not reject a valid normalized UI setting because the old helper capped raw radius at 8.

Record normalized settings, effective pixel values, and a seam algorithm version in output metadata. Verify that the proposed defaults visibly soften a larger area than the old 12% overlap / 1.5-pixel blur baseline without washing out the whole asteroid.

## 6. Batch orchestration and publication

Target job progression:

`queued -> running -> assembling -> compounding -> completed`

If compounds are explicitly disabled, finish after `assembling`.

Implementation sequence in `serve.py::run_batch`:

1. Validate settings and pin the preset revision and compound seed before launching Blender.
2. Generate and assemble the normal atlas through the existing code path.
3. Persist the normal result and mark that artifact ready immediately.
4. Enter `compounding`, then call the shared compound builder using the newly created normal atlas JSON and frozen settings.
5. Publish the compound PNG/JSON atomically, persist its result, and mark the whole job completed.

Keep `job.result` as the existing normal result to avoid breaking older clients and history. Add `job.compound_result` and explicit compound stage state/error fields. Use per-output readiness instead of inferring readiness only from the overall job status.

Add `compounding` everywhere active states are recognized: server admission, cancellation, restart recovery, browser polling, badges, and disabled Generate behavior. The one-active-batch restriction lasts through compound completion.

Extend the builder with cancellation/progress hooks. Check cancellation between groups/images, during long placement searches, before image serialization, and before atomic publication. Raise a distinct cancellation outcome, not a generic geometry error. Honor cancellation during the CPU stage even though Blender has already exited.

Use stage-labelled progress: rendering frames, assembling normal atlas, then composing `completed / total` compound images. Do not display normal rendering at 100% as if the whole job has finished.

Failure rules:

- Normal generation or assembly failure: fail as today; compounds do not start.
- Compound failure: overall job is failed with a compound-specific error, but the successful normal result remains viewable and downloadable.
- Cancellation after normal publication: job is cancelled; normal result remains available; incomplete compounds are not published.
- Restart during compounding: recover as interrupted/failed while preserving already published normal output. No silent resume or regeneration.

Do not overwrite any existing output directory. Continue using atomic staged publication under the batch directory. A new batch has a new job ID; historical output stays immutable.

## 7. Files, metadata, routes, and compatibility

Keep existing normal paths and URLs unchanged. Store integrated compounds using the existing convention:

```text
batches/<job-id>/atlas.png
batches/<job-id>/atlas.json
batches/<job-id>/compounds/seed-<resolved-seed>/atlas.png
batches/<job-id>/compounds/seed-<resolved-seed>/atlas.json
```

Add fixed compound routes such as `/files/<job-id>/compounds/atlas.png` and `/files/<job-id>/compounds/atlas.json`. Resolve the storage seed from the persisted job settings. Use explicit allowed filenames, verified batch roots, and artifact-ready state. Do not introduce arbitrary path parameters or expose unfinished staging files.

Normal downloads must work after normal publication even when the job is still compounding or subsequently fails/cancels. Compound downloads require their own completed publication state.

Version the new compound metadata contract separately from normal atlas schema 1/2. Retain:

- `kind: compound_asteroid_atlas`, `animated: false`, image dimensions, grid-cell dimensions, packing metadata, seed, and all effective compound settings.
- `variant_count` as the number of distinct material identities; add `group_count` for `(asteroid_index, material_id)` groups.
- Each compound's `source_asteroid_index`, stable material identity, display variant, source family, shape, source frame references, source offsets, and occupied local cells.
- Each packed image's compound ID, rectangle, clockwise `rotation_degrees`, rotated `local_occupied_cells`, and absolute `occupied_cells` in the atlas. Compound construction shape and source offsets remain unchanged by packing.
- A grouping/algorithm version so new results are distinguishable from older compounds that mixed asteroid indices.

New packed compound exports use `schema_version: 3`,
`packing_version: rotated-occupied-cells-v1`, and `extraction: occupied-cells`.
Try deterministic packing in triple-first, grouped-double, and original order, testing nearby
widths for automatic columns. Keep explicit columns fixed and retain the former
rectangle layout as a fallback so a previously fitting layout remains available.
Choose the smallest valid area; use deterministic tie-breaking. Rotate finished
square-cell triples by quarter turns and rectangular-cell triples by half turns,
without resampling pixels. Doubles retain their construction orientation.

Occupied cells never overlap. Bounding rectangles may overlap, so copy only each
frame's owned cells into the atlas; pasting a full rectangle would erase neighbors
through an L's transparent corner. Extraction must similarly mask unused cells.
`extract_compound_frame(atlas, frame, cell_width, cell_height,
restore_orientation=False)` performs this extraction; setting
`restore_orientation=True` also undoes the recorded packing rotation. See the
README for a runnable Python example. Legacy frames retain rectangle extraction.

Retain provenance even though all source references now share one asteroid index. Use `source_asteroid_index` rather than implying that every compound is itself an original asteroid.

Older normal jobs and standalone compound exports must remain on disk and readable according to their existing schemas. New grouping rules do not retroactively rewrite them. Update the standalone CLI to use the same grouping/settings implementation so the web and CLI do not diverge.

## 8. Web tabs and history

Add accessible Normal atlas and Compounds tabs in the output panel, separate from the material editor's Ores/Crystals tabs.

- Each tab needs its own image URL/cache, loading/error state, zoom state, metadata summary, and PNG/JSON download targets.
- The Compounds tab describes static images and double/triple counts, not animation frames or uniform frame size. Report base grid-cell dimensions and mixed footprints.
- Normal output becomes visible as soon as it is ready. The Compounds tab can show pending/progress while its stage runs.
- Distinguish not generated for an older batch, explicitly disabled, currently generating, failed/cancelled, and ready states.
- On compound failure, leave Normal usable and show the error in Compounds with the overall stage status.
- Switching job history must clear or replace both previews, metadata, and downloads. Guard delayed image callbacks against the wrong job/tab.
- Preserve Fit/1x/2x behavior, downloads, rectangular cell labels, and mobile usability. Implement keyboard tab navigation and correct ARIA tab/panel relationships.
- Do not automatically create compounds when merely selecting an old job.

## 9. Admission limits and estimates

Preserve the existing per-atlas limits: 8192 pixels per side, 16,777,216 pixels, and 4096 output images for compounds.

Compute `G` from effective asteroid count and the selected preset/export mode, including empty-preset and plain-only behavior. Compound output now grows with asteroid count; the previous five-per-variant estimate is no longer valid.

Before launching Blender, run the pure compound layout planner using the resolved seed and intended group shapes. Validate actual row/column packing, not just the `12 * G` occupied-cell lower bound. Account for packing gaps, selected rotations, and explicit column counts. Normal and compound atlas limits must both pass when compound generation is enabled.

Frontend estimates must show normal frames and compound image counts separately. If the compound seed is still blank, atlas dimensions are an estimate; use a conservative estimate and label it accordingly. Server preflight is authoritative after seed resolution. Never silently truncate groups to satisfy a budget.

## 10. Implementation order

1. Add focused tests for per-index grouping and duplicate-free selection; change sampler/provenance accordingly.
2. Extract/reuse pure compound planning for settings validation and size admission. Add frozen compound settings and legacy defaults handling.
3. Implement wider seam bands, independent exterior protection, stronger defaults, and explicit overlap semantics; keep source alpha and footprints unchanged.
4. Add cooperative progress/cancellation to the builder and placement loop; preserve atomic publication.
5. Chain the compound stage in the server; persist normal readiness first; add fixed download routes and restart/failure handling.
6. Add settings controls and the two output tabs; update history, polling, Reset, estimates, and partial-result display.
7. Update CLI help and README with the changed grouping, defaults, metadata, and workflow.
8. Run targeted tests, full backend tests, real browser checks, and isolated real batch comparisons. Preserve the original-rendering regression.

## 11. Acceptance tests and completion evidence

### Selection and layout

- Multiple asteroid indices and materials: every composite references exactly one index and one material identity.
- Duplicate display names do not merge material IDs.
- For every group, three selected frame indices are distinct; doubles contain the three unique pairs; triples use different L orientations.
- Exactly `5 * G` static images, with `3 * G` doubles and `2 * G` triples.
- One or two frames per index fails preflight with compounds enabled, even if pooling indices would provide three frames. Explicit normal-only generation remains possible.
- Same seed/settings/source produce identical selections, offsets, images, and metadata. Adding a different group does not change existing groups' selections.
- L holes remain transparent after masked extraction; packed bounding rectangles may overlap but owned cells never do. Test square, portrait, landscape, and underfilled source frames.
- Test every pair of L orientations and prove a compact pair uses six cells instead of eight when the grid permits it. Verify deterministic placement and frame ordering.
- Extract owned cells and undo packing rotation; the resulting pixels must exactly match the original composite. Source selections, construction shapes, offsets, and source files remain unchanged.
- Verify explicit columns, cancellation during packing, atlas limits, and that the selected atlas area is no greater than the retained rectangle-layout fallback.

### Overlap and seams

- Measure actual opaque intersections against the configured minimum for every arm/pivot pair.
- Increasing overlap on controlled fixtures requires at least as much shared area; impossible settings fail clearly rather than being clamped.
- New seam defaults alter a visibly wider internal region than the old implementation.
- Larger blur radius does not accidentally suppress the seam mask through excessive exterior erosion.
- Composite alpha is unchanged by seam softening; exterior pixels and the missing L cell are unchanged; no dark transparency halos.
- Compare real plain, ore, crystal, and pixel-art examples at old and proposed settings, including narrow joins.

### Server and UI

- One Generate request produces both outputs and immutable snapshots of overlap, blur, and seed settings.
- Verify stage progression, progress counts, one-job admission, compound cancellation, errors, interrupted-server recovery, and atomic publication.
- Normal downloads work after normal readiness despite compound-stage failure or cancellation; unfinished compound files are never served.
- Compound budget violations are rejected before Blender launches.
- Both tabs show correct previews/downloads for the selected job at desktop and mobile widths, including rapid history switching and delayed image loads.
- Legacy jobs show normal output plus a truthful not-generated compound state; no automatic backfill.
- Original materials still pass the real Blender comparison against the original renderer; source atlases and saved presets remain unchanged.

Existing checks to extend/reuse:

```powershell
python -m unittest discover -s tools/asteroid_generator/tests
python tools/asteroid_generator/tests/verify_default_rendering.py
python tools/asteroid_generator/tests/verify_rectangular_frames.py
```

The last recorded backend run before the original handoff passed 58 tests. That baseline does not establish completion of the updated acceptance criteria; record fresh results for each implementation change.

Completion evidence should include the test results, two example batches with multiple asteroid indices, screenshots of both tabs, and before/after seam crops showing the increased overlap and wider blur. Record any visually adjusted defaults in this plan and the README.


Packing verification (2026-11-21): 69 asteroid backend tests passed, including
all L-orientation pairs on square, portrait and landscape grids, collision-free
cell ownership, exact extraction/inverse rotation, cancellation and atlas limits.
Repacking the two latest completed 40-compound batches into isolated temporary
outputs reduced 704 x 768 to 640 x 640 (24.24% less area) and 704 x 704 to
704 x 576 (18.18% less area). All 80 extracted compounds matched their original
RGBA bytes after undoing packing rotation. A 4,000-image planning check finished
in 6.44 seconds. These checks cover packing; they do not establish completion of
the original handoff's outstanding admission or browser-verification targets.
