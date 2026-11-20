**Implementation handover: curated body collections and quadrant-based universe clusters**

Status: implementation plan only. Application changes and destructive cleanup are future implementation steps. This document consolidates the agreed requirements and supersedes earlier proposals for automatic sprite catalogues and a central ultra-large system.

**1. Final workflow and scope**

The application has two explicit stages:

1. **Build a preset.** Choose body types, predefined size categories, and colors. Generate nine animation-frame candidates, inspect their thumbnails, and add only selected frames to collections of suns, planets, and moons. Save the collections, their actual image files, and the universe settings together as a self-contained preset.
2. **Generate a universe.** Select a saved preset and a universe seed. Arrange systems according to the quadrant/cluster rules and choose their appearances exclusively from that preset's accepted collections. This stage must not invoke Godot, generate new body appearances, or silently add assets.

The same saved preset revision, universe seed, and generator version must reproduce the same geometry and asset selections. Saved images make this independent of subsequent changes to PixelPlanets or the collection renderer. Pixel-identical map exports additionally require the same image-library and font versions; record those dependencies.

Scope remains the local prototype under `tools/universe_poc/`. Preserve Godot/C# game code, including `InventoryController.cs`. Faction AI, gameplay stations, ships, combat, trading, multiplayer replication, and live orbital simulation remain future work.

**2. Agreed rules and explicit assumptions**

- Four clusters, with one big-star system assigned to each world quadrant: northwest, northeast, southwest, southeast.
- Randomly permute one ultra-large and three large anchors among those quadrants. The ultra-large system no longer occupies the world center.
- Sample anchor positions within their usable quadrant areas. Do not snap them to quadrant centers, mirror their positions, or force identical cluster shapes.
- Place medium systems around their assigned anchors, then use small systems to fill available local pockets.
- Preserve larger empty gaps between clusters. Ships can eventually cross those gaps; distance is a travel-cost barrier, not an impassable boundary or a mandatory travel lane.
- Initial population remains 22 systems: 1 ultra-large, 3 large, 6 medium, 12 small.
- Every candidate body image initially renders at 4096 x 4096. The largest sun retains that resolution; smaller bodies receive derivatives made directly from the original.
- Dithering defaults to off. Body appearances are static selected frames in the generated universe.
- The existing four size categories remain: `ultra_large`, `large`, `medium`, `small`.

Implementation assumption: small systems fill gaps **within clusters**, preserving the chosen inter-cluster voids. The user did not explicitly resolve the earlier question about small systems between clusters; this assumption follows the agreed travel-barrier goal. Do not introduce inter-cluster stepping-stone systems without a later specification change.

Implementation assumption: quadrants constrain anchor centers, while member systems may extend across a quadrant axis if their cluster remains compact and all separation rules pass. Quadrants are placement guides, not rectangular clipping masks.

**3. Collection-builder interface**

Provide a dedicated collection-authoring view, separate from universe-layout settings.

| Control or action | Required behavior |
| --- | --- |
| Body role | Choose Sun, Planet, or Moon; filter allowed types accordingly. |
| Type | Choose an allowed PixelPlanets scene from the catalogue below. |
| Size categories | Select one or more of the four predefined categories. Show the resulting world diameters and final texture dimensions. |
| Colors | Show the selected type's actual editable palette slots, initialized from upstream defaults. Save exact palette values with each accepted asset recipe. |
| Asset seed | Controls the generated body's surface, independently of the universe seed. Provide an explicit new-seed action for another appearance. |
| Dither | Default off; part of the asset recipe. |
| Generate nine frames | Capture nine phases of the same body, then display a 3 x 3 thumbnail grid with frame numbers. |
| Select frames | Allow individual selection, select all, clear selection, and a larger inspection view. |
| Add selected | Add only selected frames to the draft collection for the chosen role and size categories. |
| Collection browser | Filter by role, size, and type; show counts, names, thumbnails, and removal from the draft collection. |
| Save preset | Save settings and accepted assets together. Unsaved candidates are not part of the preset. |

Generating candidates must not automatically accept any of them. Adding the same accepted frame/size recipe twice must not duplicate its sampling weight. Changing builder settings starts a new recipe; it does not recolor or replace existing collection entries.

When recipe fields change after preview generation, mark the grid as belonging to its original recipe and require regeneration before adding it under the changed settings. Avoid a mismatch between displayed controls and the images actually accepted.

Keep palette editing inside the builder. Optional reset-to-default and explicit randomize-palette actions are useful, but there is no mandatory three-schema catalogue for every type and no automatic generation of all type/color combinations.

Type availability:

| Role | Allowed types |
| --- | --- |
| Suns | Gas Giant 1, Star |
| Planets | Terran Wet, Terran Dry, Islands, No Atmosphere, Gas Giant 2, Ice, Lava |
| Moons | All planet types above, plus Asteroid |

Black Hole and Galaxy remain excluded. The type catalogue belongs to the builder/backend; it is not a universe-generation knob.

**4. Nine-frame capture semantics**

Generate nine frames from **one body recipe**, not nine independently randomized bodies. Keep the asset seed, colors, lighting, dimensions, dithering, and base orientation fixed. Change only animation phase.

Follow the upstream export convention: `set_custom_time(i / 9)` for frame indices `i = 0..8`. This gives normalized phases from `0/9` through `8/9` without duplicating both endpoints. These are normalized export phases, not seconds. Source evidence: PixelPlanets `GUI/GUI.gd`, `export_gif()`, samples `i / frames` in the same way.

Respect scene-specific time behavior. Star layers and gas-planet rings use different internal multipliers. Asteroid's `set_custom_time()` changes rotation, while its normal `update_time()` does nothing. Apply base rotation before custom time; calling `set_rotates()` afterward can overwrite the chosen Asteroid frame. Verify this explicitly in renderer tests.

For each candidate, capture a transparent 4096 image, then derive browser thumbnails and requested size outputs. Changing selected size categories must not require another GPU capture of the same recipe/phase. Keep frame labels visible and preserve each selected frame's original phase even when only a subset is accepted.

Recipe metadata must include role compatibility, type/scene, asset seed, exact palette, phase, frame number, base orientation, lighting, dither, source resolution, renderer/engine versions, and upstream/adapter fingerprints. Derivative metadata additionally includes size category, target dimensions, resize method/version, and source-image checksum.

**5. Preset ownership, identities, and deterministic selection**

Presets own the actual accepted PNGs, thumbnails, retained 4096 originals, recipes, collection membership, and universe settings. A preset must be portable by copying its directory. It must not depend on a draft, an old output folder, another preset, or an external cache.

Use immutable image assets and stable content identities. Separate the source identity from the derivative identity: the latter includes source identity, target dimensions, and resize recipe. Store full checksums even if directory IDs use shorter filesystem-safe forms. Detect identity collisions rather than overwriting a different file.

Retain the requested human-readable `type_colorSchema_order` display convention, for example `star_amber_03`. Here the schema identifies the accepted recipe's saved palette, and the order is its original candidate frame number. Automatically assign a stable palette label if the user does not name it. This label is not the unique asset ID; different seeds can produce different images with the same display name.

Loading a saved preset opens an editable draft. Saving changes creates a new immutable revision manifest and updates the preset's current-revision pointer. Old revisions continue to reference their original immutable assets. Removing an entry from a draft does not delete files needed by a saved revision. First release does not need automatic garbage collection.

Universe generation pins one saved revision at start. Draft edits made while it works must not affect that generation. Save As copies the needed revision and assets into an independent preset; never create references into the original preset's folder.

For each generated body, select uniformly from accepted entries in the required **role + size category** pool, with replacement. More accepted entries of a type give that type more opportunities to be selected. Do not retain the old uniform-type-then-variant selection algorithm or silently borrow from another size/role.

Sort pool entries by stable asset identity before seeded selection. Do not use filesystem order, timestamps, UI order, or Python's process-randomized `hash()`. Use separate deterministic random streams for system contents, cluster assignment, positions, and appearance selection. Changing the universe seed must never modify collection assets.

Preflight collection coverage against enabled population settings. A required pool must contain at least one valid accepted image; a role whose configured count can never be positive does not need a pool. Show missing role/size combinations before starting expensive work. Missing or altered files produce a clear error, never an automatic replacement render.

**6. Texture sizes and changes to size settings**

Retain the existing proportional rule:

```text
final_pixels = round(largest_sun_texture_pixels * body_world_diameter / largest_sun_world_diameter)
```

For this milestone, `largest_sun_texture_pixels` is fixed at 4096, matching the user's requirement. Replace the old editable largest-texture control with a read-only resolution display in the builder. Current sun outputs are 4096, 2048, 1434, and 819 pixels across for ultra-large through small; other body roles scale by their own world diameters. World size and map-export scale remain independent of source image quality.

Retain accepted 4096 originals so future body-size changes can produce correct derivatives without Godot. A change to body diameters must explicitly mark affected draft derivatives for rebuilding. Rebuild them from the originals during preset preparation, assign new derivative identities, and save a new revision. Do not silently mutate saved revisions or resize collection files during universe generation.

**7. Semantic storage layout**

Replace timestamped catch-all `runs/` folders with directories organized by ownership and purpose. Keep all local data under the prototype folder.

```text
tools/universe_poc/
  IMPLEMENTATION_PLAN.md
  config.json                         # application defaults for new drafts
  presets/
    README.md
    <preset-id>/
      preset.json                     # name, stable ID, current revision
      revisions/
        <revision-id>.json            # immutable settings + collection membership
      sources/
        <type>/<source-id>/
          source.png                  # accepted 4096 original
          recipe.json
      collections/
        <role>/<size-category>/<type>/<asset-id>/
          sprite.png                  # accepted final-size derivative
          thumbnail.png
          asset.json                  # source reference, dimensions, checksums
      attribution/
        LICENSE.PixelPlanets
  workspace/
    drafts/<draft-id>/
      draft.json
      candidates/<batch-id>/
        batch.json
        frame_01/                     # through frame_09
          source.png
          thumbnail.png
      accepted/                       # staged assets not yet saved to a preset
    renderer/<renderer-fingerprint>/  # prepared offscreen renderer copy
  exports/
    <preset-id>/<revision-id>/<generator-version>/seed_<seed>/
      inputs.json
      manifest.json
      overview.png
      collection_catalogue.png
      layouts/
        layout_01/
          layout.json
          map.png
          screen.png
        layout_02/
        layout_03/
  diagnostics/
    collection_jobs/<job-id>/
    universe_jobs/<job-id>/
  cache/
    derived_images/                  # disposable; never required by saved presets
```

`<role>` is `suns`, `planets`, or `moons`. IDs must be safe, reasonably short path components. Names presented in the UI are metadata, not arbitrary paths. Relative references inside presets resolve against that preset's root. Keep all historical revision references within the same portable preset.

The export manifest records the exact preset revision/content fingerprint, asset checksums, seed, generator version, and image/font dependencies. Keep job timestamps and timing logs in diagnostics; do not let them change deterministic layout content. Repeating an identical export may reuse a verified completed output. Publish new output atomically and never serve partially written results as complete.

Update ignore rules for workspace, exports, diagnostics, and disposable caches. Curated presets are intentional authored data and must remain eligible for backup/version control; account for their binary size and existing repository asset policies. Do not silently commit generated assets.

**8. Quadrant and cluster placement algorithm**

Preserve existing planetary/lunar generation and clearance checks. Compute each system's full envelope before placing its center.

1. Create the one ultra-large and three large anchors, plus requested medium and small systems, with stable system identities and independent content seeds.
2. Seededly permute the four anchors among the four quadrants. Remove the old near-world-center rule for the ultra-large system.
3. Assign medium systems to clusters with a balanced allocation. For six mediums, shuffle the initial `2, 2, 1, 1` allocation independently of which anchor is ultra-large.
4. Sample anchor positions broadly within their usable quadrants. Check actual footprints against map boundaries and leave feasible room for members. Reject and retry positions instead of clamping them toward quadrant centers.
5. Place medium members relative to their anchor using seeded candidate sampling, varied angles/distances, and cluster-specific shape/orientation. Enforce the internal gap and a maximum cluster spread.
6. Fill remaining pockets with all requested small systems. Score feasible candidates for useful local coverage near their assigned cluster; randomize among suitable candidates. Keep total counts exact and avoid identical rings or an artificially identical small-system count in every cluster.
7. Enforce cross-cluster separation between actual system envelopes using a larger gap than within a cluster. Do not reserve oversized circular cluster bounds as the authoritative collision shape.
8. Retry a failed cluster locally within a bounded budget, then retry the overall anchor arrangement if necessary. Never silently drop systems, enlarge the map, or weaken gaps.

Use a separate local-neighbor distance criterion to prevent accepted small systems becoming isolated satellites. After placement, a graph linking members within that local gap threshold must connect back to the anchor. This graph is a geometry check; it does not restrict future ship movement.

Record stable numeric cluster indices, quadrant, anchor/member references, world positions, world-center distances, and anchor-relative distances. Do not silently reuse the old `center_radius_world` field for a different measurement. Keep future faction ownership separate from geographic cluster identity.

Prototype defaults must be tuned on representative seeds. Begin with the existing 192,000 x 108,000 world, existing system dimensions, and 3,500 internal gap; choose the larger inter-cluster gap and spread limits only after checking feasibility. The current central-sized system occupies roughly 50,000-60,000 world units across before neighboring systems are added. If the desired separation cannot fit, report the needed map/size adjustment explicitly.

**9. Web application and API changes**

Present two clearly labeled stages: **Preset builder** and **Universe generator**. The preset builder owns appearance controls, candidate jobs, accepted collections, readiness, and save/load/revision actions. The universe generator selects a saved revision, takes a seed, shows its layout settings, and generates/browses outputs. Editing those settings creates a draft/new revision rather than silently overriding the selected saved preset.

Remove these obsolete universe controls and their configuration paths:

- Per-type color-schema sections and automatic three-schema generation.
- Automatic planet, sun, and moon variant counts; the user's accepted entries now determine variety.
- Editable type-distribution lists and implicit automatic sprite-catalogue generation.
- Central ultra-large placement, world-centered placement bands, and the old global horizontal-stretch meaning.

Move type, palette, asset seed, dither, and rendering-job controls into collection authoring. Retain relevant world dimensions, population/body dimensions, orbit settings, map-export controls, seed, and layouts-per-generation. Rename any retained setting whose meaning changes; do not leave misleading inactive controls.

Add cluster controls for internal gap, inter-cluster gap, spread, shape variation, small-system fill/neighbor distance, and placement attempts. Show the required one-ultra-large/three-large anchor arrangement explicitly. Add cluster labels/outlines and optional quadrant guides to map overlays, plus per-cluster population counts in summaries.

Preserve hover/focus help for every new and retained setting. Explain effect, default, min/max, units, and dependent limits. Defaults come from application/type defaults, not the edited preset. Distinguish unrestricted practical limits from actual parser/renderer bounds. Do not add unnecessary browser-side validation; retain the backend checks needed for coherent geometry, readable assets, and safe file access.

Extend backend responsibilities to list the type/size catalogue, create/read drafts, launch/poll candidate jobs, add/remove accepted draft entries, save/load/list preset revisions, preflight collection coverage, launch universe generation, and list exports. Use opaque server-owned IDs in requests. Update static-asset routes if splitting the browser code into modules.

Replace the old scalar-only preset comparison with a versioned model supporting collection membership and asset references. Keep JSON requests limited to metadata; serve images as files rather than base64 payloads. Restrict file serving to validated preset/candidate/export assets and retain localhost request protections.

Candidate rendering needs progress, cancellation, and useful errors. Serialize GPU jobs initially. A failed/cancelled batch must not appear complete or alter saved collections. Saving uses a staging area and atomically publishes a revision only after every required asset is present. Stale browser defaults or deleted presets should prompt refresh/reselection rather than retaining misleading visible data.

**10. Performance improvement step**

The primary improvement is architectural: universe generation performs **zero GPU captures** and reuses accepted preset files. The previous estimate of 216 automatic source renders and 1,116 automatic outputs is superseded; curated collection size now determines available appearances and disk usage.

For authoring, render each of the nine unique source frames once, then reuse it for every selected size category. Use recipe/phase fingerprints for exact candidate reuse, including renderer/upstream versions. Do not treat a cache hit as collection acceptance. Keep presets independent of any disposable cache.

Process one 4096 source and its derivatives at a time. An uncompressed RGBA source is about 64 MiB; do not keep a whole collection of originals in memory. Generate browser thumbnails and lazy-load them instead of sending full-size sources for the grid.

Reuse one SubViewport during a batch, preserving clear/frame-synchronization behavior. Reuse scenes only after verifying that shader/material mutations cannot leak between recipes. Reuse a prepared renderer copy keyed by source and adapter fingerprints; never modify original upstream assets.

During map assembly, cache sprites at their required map-display dimensions and bound that cache. Avoid retaining every 4096 source or repeatedly resizing the same accepted image per occurrence. Preserve existing lighting orientation and alpha behavior.

Keep largest-footprint-first placement, independent random streams, local retries, and cheap geometric rejection checks. At 22 systems, profile before introducing a spatial index. Add one only if larger configurable populations demonstrate a bottleneck.

Measure candidate-render time, capture count, preset-save time, universe-layout time, map-export time, peak memory, placement retries, and seed success rate separately. Optimize without changing selected pixels, counts, or spacing rules silently.

**11. Cleanup and implementation sequence**

1. **Inventory and clean obsolete data.** Respect existing working-tree edits. Ensure editor/generation jobs are stopped. The user has authorized clearing old `runs/` contents and old saved presets because they are incompatible. Delete legacy runs, temporary QA output, request logs, latest pointers, and legacy preset JSON files; keep documentation, this plan, source code, and upstream assets. Verify resolved targets stay inside the explicit tool directories and handle Windows long paths. This is a one-time migration, never startup behavior for new curated presets.
2. **Implement storage and versioned models.** Create self-contained preset/revision/asset storage, drafts, semantic exports, checksums, atomic writes, and clear incompatibility errors. Update ignore rules and filesystem access routes.
3. **Implement collection rendering and authoring.** Add fixed-recipe nine-phase jobs, thumbnail inspection/selection, role/size pools, accepted-source retention, and preset save/load. Verify curated presets remain usable after drafts/caches are removed.
4. **Switch generation to accepted assets.** Remove automatic catalogue creation from the universe path, implement stable pool selection and completeness checks, and preserve appearance names/metadata.
5. **Implement quadrant clusters.** Replace global bands with the placement algorithm above, add cluster metadata, and extend geometry validation.
6. **Update all web settings and previews.** Complete two-stage navigation, settings cleanup, tooltips, cluster overlays, readiness indicators, preset revisions, and semantic export browsing.
7. **Optimize and measure.** Apply the performance improvements above, comparing source captures, memory, and stage timings with an unoptimized baseline of the new workflow.
8. **Remove superseded code and finish documentation.** Delete obsolete run-folder routing, old band validators, automatic variant/schema branches, and outdated tests/help text. Update README, preset format documentation, and UI terminology. Keep runtime diagnostics needed to investigate failures.
9. **Verify and create a new demonstration.** Author a small complete preset through the UI, then produce a fresh clustered universe from that saved preset. Clearly distinguish these new demonstration assets from the cleared legacy data.

Likely implementation areas: `layout.py`, `generate.py`, `map_render.py`, `serve.py`, `godot_adapter/render_sprites.gd`, the browser files, defaults, tests, and documentation. Separate collection/preset storage and rendering-job responsibilities into focused Python modules as needed. Split the growing browser code into manageable settings/help, collection-editor, and output-gallery modules without adding a required frontend build pipeline.

**12. Verification and completion criteria**

- One recipe produces exactly nine phase samples with fixed surface seed and colors; selecting three adds exactly those three frames per selected size, with their correct frame identities.
- Each allowed type works, including Asteroid rotation, Star layers, and ringed gas planets. Excluded role/type combinations cannot enter generation pools.
- All captures begin at 4096. Largest-sun outputs stay 4096; smaller derivatives have the expected dimensions and are generated directly from their original. Thumbnails are separate from generation assets.
- Saving, reloading, copying, and Save As preserve accepted pixels, recipes, settings, and collection membership. Removing candidates/caches does not break a saved preset. Existing saved revisions survive later draft edits/removals.
- Empty required pools, missing files, checksum mismatches, stale derivatives, cancelled jobs, and interrupted saves have actionable failures without silently creating replacement content.
- Same saved revision and seed reproduce geometry and asset selection regardless of directory enumeration or UI order. With pinned rendering dependencies, repeated map exports match pixel hashes. Timing logs are excluded from deterministic comparisons.
- Universe generation succeeds from saved assets without launching Godot, including when the source PixelPlanets project is unavailable.
- Across hundreds of seeds: all four quadrants receive one anchor; the ultra-large assignment varies; positions are reproducible and vary away from quadrant centers; every requested system appears once; local clusters remain connected; all map, orbit, internal, and inter-cluster clearances pass.
- Changing the seed rearranges/selects accepted assets but never mutates collection files. Increasing layouts per generation preserves earlier layout identities.
- Previews show cluster identity and population clearly. Visually inspect multiple seeds for organic shapes, useful small-system infill, and visible empty space between clusters.
- Browser tests cover the two stages, all nine thumbnails, selection/add/remove, multi-size acceptance, readiness, save/load/revisions, settings/tooltips, keyboard use, responsive layout, and export browsing.
- Record performance measurements and verify unchanged original upstream assets and preserved licensing.
- No game-code changes, faction simulation, automatic legacy-preset migration, or mandatory cross-cluster travel lanes are required for this milestone.

Deliverable: a user-authored, portable preset of pregenerated suns/planets/moons, and a deterministic universe generator that consumes it to produce four quadrant-anchored clusters through the updated web interface.
