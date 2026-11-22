# Asteroid fields initialization and runtime plan

Status: runtime implemented, 2026-11-22; acceptance evidence and remaining limits are recorded in section 13. The user-approved decisions and delegated defaults are recorded below. Numeric tuning values remain acceptance targets unless accompanied by measured evidence.

This is the consolidated successor to [asteroid-collider-initialization.md](asteroid-collider-initialization.md). It expands the outcome from prepared colliders to pooled, synchronized asteroid fields near the initial spawn. The earlier document is historical context; its legacy JSON readers, material identities, three-batch assumption and deferred pooling are superseded here.

## 1. Outcome and epic roadmap

The current increment delivers two development asteroid fields assembled from matching visual families, with shared prepared assets, pooled instances and ship collision. Each asteroid receives a random initial orientation and then remains stationary, without drifting or continuous rotation. Asteroids may slightly overlap without colliding with each other. The host and clients must agree on the obstacles before players can move.

The wider epic ends with players harvesting asteroid fields using a mining laser. Roadmap:

| Plan | Outcome |
| --- | --- |
| 1. Fields and collision, this plan | Definitions, initialization, collider preparation, pooling, placement, synchronization and a development resource fixture. |
| 2. Mining interaction | Mining-laser targeting and feedback, host-authoritative hardness/resource state, depletion and corresponding replication. |
| 3. Resource harvesting | Resource-item mapping, yield delivery, capacity/failure rules and the complete multiplayer harvesting loop. |

Mining, damage, depletion, rewards, fragmentation and changing collision geometry are outside plan 1. Mock mining properties are loaded and validated as content; their behavior is not implemented here.

## 2. Agreed content model

Definitions live under `sMPGWM.Game/assets/game_data/asteroids/`, with a matching draft-07 YAML schema for each document:

| Definition | Responsibility |
| --- | --- |
| `asteroid_types.yml` | Shared gameplay types, independent of atlas, archetype and appearance. |
| `asteroid_families.yml` | Atlas images, named archetypes, visual families and appearances. |
| `asteroid_field.yml` | Field presets selecting weighted families within one atlas and archetype. |

The hierarchy is:

```text
asteroid_atlas_01
  green_a
    plain       -> appearances 1..13
    ore_iron    -> appearances 1..13
    ...
  green_b
    plain       -> appearances 1..13
    ore_iron    -> appearances 1..13
    ...
```

`green_a` replaces generator source index 0; `green_b` replaces source index 1. Numeric source indices remain a generator concern. A visual family is identified by `(atlas_id, archetype_id, type_id)`; an appearance adds `appearance_index`. Atlas paths and packed coordinates do not define identity. Same-named archetypes in different atlases remain separate.

Current content contains 8 shared types, 2 archetypes, 16 families and 208 appearances: 128 singles, 48 doubles and 32 triples. Each current family has singles 1-8 and compounds 9-13. IDs remain stable across repacking; these member counts are not hardcoded limits for future atlases.

The shared type IDs are `plain`, `ore_iron`, `ore_coal`, `ore_titanium`, `ore_organic`, `crystal_uranium`, `crystal_red` and `crystal_purple`. All resource types currently specify inclusive mock resource ranges of 50-150; plain specifies 0-0. Every type specifies hardness 200-300. These are per-instance ranges shared by all appearances of that type. Footprint size does not implicitly multiply the values. Load and validate these ranges now; sampling and changing the values belong to the mining plan.

The development presets select `asteroid_atlas_01/green_a` (`development_resources`) and `asteroid_atlas_01/green_b` (`development_resources_green_b`). Both use the same relative per-instance weights: 60 plain, 15 iron, 8 coal, 5 titanium, 4 organic, 3 uranium crystal, 3 red crystal and 2 purple crystal. A field must contain plain and at least one matching resource family. Multiple resource families are permitted; atlas/archetype boundaries must not be crossed.

A family contains varied appearances, not an animation. Matching plain/resource families do not imply matching individual compound silhouettes.

Choose appearances uniformly within the selected family. For the current 13-member families this yields expected proportions of 8/13 singles, 3/13 doubles and 2/13 triples, not per-field quotas. Both presets explicitly declare `appearance_selection: uniform`, radius 384, pair overlap ratio 0.05 and total overlap ratio 0.10.

## 3. Definition loading and validation

Use the existing gameplay-definition loading and override conventions. Register the current YAML files explicitly with `DefaultDirectory = "asteroids/"` and `UserDirectory = "asteroids/"`, giving defaults under `res://assets/game_data/asteroids/` and overrides under `user://config/asteroids/`. Keep an explicit array of atlas-family catalogue sources, initially containing `asteroid_families.yml`; future atlas files add registrations using the same schema. Reject duplicate atlas IDs rather than merging them. Do not scan generator batches or hardcode exactly three atlases. External discovery of additional mod packs is outside this increment.

The game consumes the new YAML contract and PNGs. It does not require the original `atlas.json` files or support their legacy schemas. The generator can retain its own metadata outside the game's runtime content contract.

Validation must cover schema versions, scoped ID uniqueness, finite ordered ranges, positive finite weights, shared type references, field-to-family references, required plain/resource membership, finite placement values, ordered overlap limits, image existence, grid alignment, rectangle bounds, distinct occupied cells and allowed rotations. JSON Schema validates document structure; cross-file references, uniqueness by ID, `min <= max`, total population limits and geometric consistency need semantic validation.

Reject invalid required content before readiness with file and content identity in the diagnostic. Keep appearance/member indices distinct from catalogue numeric indices used at runtime and over the network. Assign zero-based catalogue indices by ordinal sorting of `(atlas_id, archetype_id, type_id, appearance_index)`, sorting the last component numerically. Sort type and field-preset IDs ordinally as well; YAML array order must not affect numeric references.

## 4. Initialization timing and lifetime

Asteroid asset preparation runs during the session loading screen, before gameplay activation. It does not delay entering the main menu.

1. During session loading, load and validate asteroid YAML using the existing loader/schema infrastructure through a separate asteroid preparation entry point. Do not move asteroid preparation into the application's base-definition autoload.
2. During the first session loading screen, prepare every registered appearance, initially all 208.
3. Finalize shared resources and content compatibility before world/network construction.
4. Generate the authoritative field population and prewarm its required runtime instances before activation.
5. Reuse the immutable prepared catalogue for subsequent sessions with the same pinned content.

Readiness sequence:

```text
PreparingDefinitions -> DefinitionsReady
  -> PreparingAsteroidAssets -> AsteroidAssetsReady
  -> Constructing -> AwaitingSynchronization -> Binding -> Ready
```

`GameFlowManager.BeginSessionLoading()` and `SessionInitialization` are the integration points. Preserve navigation-generation checks, stopped-session checks, failure handling and cancellation. A late preparation completion must not publish into a stopped/replaced session. The currently registered asteroid catalogues are required; missing or empty required content fails preparation.

Separate process/content ownership from session ownership. The immutable definitions, catalogue, textures and prepared shapes survive session teardown and are released at application shutdown. World nodes, active records and pools belong to `SessionScope` and are released during session cleanup. Pin content for the process; edits take effect after restart. Live reload and a content-refresh UI are outside this increment. Failed preparation never publishes a partial snapshot.

Preparation must report completed/total appearances and allow loading-screen updates and cancellation. Use one bounded preparation pipeline. Background work is limited to owned byte buffers, hashing and cache I/O; initially execute engine geometry calls and resource publication on the main thread in cooperative batches targeting at most 4 ms between yields. Measure indivisible calls separately: an async wrapper does not prevent a native call from stalling. Never execute arbitrary scene/resource work inside `Task.Run`.

## 5. Appearance extraction and collider preparation

The agreed atlas contract uses 64-pixel cells. Singles occupy one cell, doubles occupy two edge-adjacent cells in a 64x128 or 128x64 rectangle, and triples occupy three cells in a 128x128 L-shaped footprint.

`rect` describes the packed pixel rectangle. `footprint_cells` describes canonical occupied cells before packing. `packing_rotation_degrees` is the clockwise rotation used by the packer. Fourteen current compounds have nonzero packing rotation.

For each appearance:

1. Rotate the canonical footprint into packed coordinates.
2. Copy only owned cells from the source PNG into a transparent canvas.
3. Undo packing rotation using exact quarter-turns.
4. Preserve the restored canvas and its center as the shared visual/collider origin.
5. Prepare one shared visual and collider set from that isolated image.

A full rectangular crop of an interlocked L can include a neighboring asteroid. Never use that crop as the final sprite or collision input. Keep cell ownership, placement footprint and detailed alpha silhouette as distinct concepts. Grid-sized artwork does not by itself require a world placement grid.

Carry forward the earlier collider approach: alpha-mask extraction, bounded simplification, validated contours and convex decomposition during loading. Preserve the L cavity and significant disconnected components. Do not substitute a whole-object convex hull or a plain-family collider for a resource appearance.

Initial versioned collision profile, subject to visual acceptance and profiling:

| Setting | Starting point |
| --- | --- |
| Alpha inclusion | Alpha >= 128. |
| Simplification | Start at 1.5 pixels; bounded candidates up to 3 pixels for the current 64-pixel cells. |
| Speck removal | Only components no larger than 4 pixels and 0.5% of opaque area; retain significant components. |
| Holes | Fill enclosed holes; preserve exterior-connected cavities and channels. |
| Complexity ceiling | 64 outline vertices, 16 convex pieces and 128 total convex-piece vertices per appearance. |
| Error ceiling | Initially 3 pixels boundary displacement, 3% added area and 5% removed area. |

Use deterministic processing and ordering. Try simplification tolerances 1.5, 2.0, 2.5 and 3.0 pixels, then 1.0, 0.5 and the unsimplified contour as bounded fallbacks. Accept the first candidate meeting both shape and complexity limits. Validate finite vertices, topology, winding, convexity, area and any quantization. Fail with an actionable appearance-specific diagnostic if none qualify. Never weaken limits automatically based on elapsed time or machine speed. These numeric targets are not yet measured acceptance evidence.

Publish shared shape resources and isolated textures once, treating them as immutable. No decoding, tracing, decomposition or disk-cache work is allowed during spawning or in the 60 FPS/30 Hz loops. Random initial world rotation applies to the whole instance, including its sprite and colliders, without rebuilding shared shapes. It is independent of the packing rotation that extraction already undoes. Use one world unit per source pixel and instance scale `(1, 1)` for this increment. Collision, placement and rendering use the same centered origin; scaling variants are outside scope.

Verify CPU-readable source bytes and YAML availability in an exported build. If exported PNG import handling prevents raw-byte access, provide an explicit byte-preserving packaged input. Do not rely solely on editor source files or GPU readback.

## 6. Cache and compatibility

Store a content-addressed collider cache under `user://cache/asteroid-colliders/<content-hash>/`, outside configuration overrides. Hash actual image bytes, relevant normalized appearance data, generation profile, algorithm/coordinate versions and relevant engine identity. Canonical geometry has its own checksum. File timestamps, absolute installation paths and cache presence do not define compatibility.

Read and hash required source inputs on first process preparation even on a disk-cache hit. Validate cache contents before use. Corrupt entries regenerate from verified source inputs; an unwritable cache allows in-memory preparation. Publish through unique staging paths and atomic rename so concurrent processes or interrupted writes cannot expose partial entries. Validate an already-published winner when another process wins the write race.

Initial admission limits are 8192 pixels per image side, 16,777,216 pixels per image, 4096 registered appearances in total and 8 MiB per YAML document. Limit accounted CPU preparation/retained buffers to 256 MiB and prepared texture pixel storage to 256 MiB, with checked arithmetic and separate measurement of engine overhead. Decode images sequentially and release temporary data. Reject a limit breach before unbounded allocation; profile these ceilings rather than silently increasing them.

The existing definition snapshot is immutable. Prepare a separate immutable asteroid definition/asset snapshot during loading and finalize a combined content digest without mutating the existing snapshot, before `NetworkManager.CreateNetwork()` captures compatibility or any lobby advertises it. Separate base-definition readiness from final compatibility readiness to avoid a circular dependency. Include type and field definitions, asset identities, prepared geometry and the asteroid protocol version. Cold and warm paths must produce the same compatibility result. Update existing startup checks so none publish the base-only digest as finalized content compatibility.

## 7. Shared data and pooled runtime

Agreed: pooled asteroids stay fixed in position and orientation after placement, and ships cannot push them. Each asteroid receives a random initial rotation; this does not mean continuous spinning. Use static physics bodies, with no recurring per-instance movement update. Animated appearance switching is outside this increment.

| Shared immutable content | Per-instance/runtime data |
| --- | --- |
| Type ranges and display metadata | Stable session instance ID and reference/index into the catalogue. |
| Atlas/archetype/family membership | World position, rotation and active state. |
| Footprint, origin, texture and collision shapes | Node/body ownership and pool lifecycle state. |
| Prepared content hashes | Future sampled mining state, added by the mining plan. |

An instance necessarily holds a reference/index to shared content; it must not copy that content. Pooled node objects still need individual transforms and physics ownership.

Reuse preconfigured instances and prewarm exactly the population needed by the accepted field layouts or restored baseline. Pools belong to the session; shared immutable assets remain reusable between sessions. Use arrays of pool buckets indexed by catalogue appearance index, so reused instances retain their configured visual and shape nodes. Do not allocate an equal reserve for all 208 appearances. Cap the session at 256 asteroid instances, independently of ship topology limits. Pool exhaustion after activation is a lifecycle error: report it without allocating, evicting an active instance or partially activating a new one. Dynamic field expansion is outside this increment.

Acquire/reset/activate and deactivate/reset/release must be explicit. Inactive instances cannot render, collide, appear in spatial queries or retain prior instance callbacks/state. Session stop releases active instances and pools. Network identity must not be inferred from a reusable pool slot; use stable session instance identities.

Ships must collide with asteroids; asteroids must not resolve collisions with each other. Reuse the existing asteroid layer and update ship masks, which currently exclude it. Apply required physics mutations at a safe engine boundary. Check player and AI ship movement and local prediction, not only an isolated body probe.

Existing hitscan masks already include asteroids. Retain that behavior: asteroids obstruct those queries, but receive no damage/mining behavior in this increment. Ensure a hit without a ship target is handled safely; do not extend ship-only sensor/targeting membership. Asteroid bodies use the asteroid layer and exclude it from their own mask; player and AI ship masks include it.

## 8. Field placement and development fixture

The host chooses the actual population and transforms. A client must not independently roll a field from local random state. A reproducible seed can aid development, but the authoritative resulting records are the synchronization source.

Agreed: each development field contains 27-32 asteroid instances, inclusive, using its preset's `asteroid_count` range. The host samples the count once independently for each field. Singles, doubles and triples each count as one instance, giving 54-64 total instances across the two fields. Use uniform integer selection within the range as the initial sampling policy.

Choose each asteroid's initial rotation once on the host, uniformly over `[0, 2*pi)` radians, and include it in its authoritative transform. Placement evaluates the footprint after that world rotation, including the rotated L-shaped empty corner; an unrotated cell-grid check is insufficient. The instance keeps this orientation for its active lifetime. A reused pooled instance receives the newly assigned transform.

Reserve one plain instance and one resource instance. Select that resource type using resource-only relative weights, then select the remaining `count - 2` types using all configured weights. Choose each member uniformly from its family's appearances. This guarantees the required composition; it does not guarantee every resource type or exact weight proportions in a small field. Apply no additional shape weights.

Use the following placement contract:

1. Each field is a disc of radius 384 world units. Require every vertex of every rotated occupied-cell square to remain inside the disc. Use the actual union of occupied squares, including the L's missing cell, rather than its enclosing rectangle.
2. Select all types, appearances and initial rotations before attempting positions. Place larger footprints first, breaking ties by planned instance order; do not reroll composition to make packing easier.
3. Sample candidate centers uniformly by disc area (`radius * sqrt(u)`, angle over a full turn). Use a 128-unit spatial lookup grid for nearby candidates, covering both fields.
4. Compute intersection area between the rotated cell-square footprints. A pair may overlap by at most 5% of the smaller footprint's area. The sum of pair intersection areas for any asteroid may not exceed 10% of its own footprint area. Check updated totals for both the candidate and every affected neighbor. Summing intersections is deliberately conservative where multiple neighbors cover the same area.
5. Permit 256 candidate positions per asteroid and four complete layout attempts per field. Keep the sampled count, types, appearances and rotations unchanged through retries; only resample positions. Yield during long preparation batches.
6. If all attempts fail, fail fixture construction with the seed, preset and placement diagnostics. Do not silently reduce the sampled population, enlarge its radius or relax overlap limits. Publish both fields transactionally after validation.

These defaults provide slightly overlapping clusters without requiring a rigid placement grid. Internal passage between every pair is not guaranteed; the protected spawn corridor and space around the two fields provide the traversable route.

Preserve the full player spawn corridor. `NewWorldState` currently uses four X columns, starting at `(640, 360)` with 140-unit spacing, while the world spawn index advances into further Y rows over time. Reserving only the first ten positions is therefore insufficient. Obtain the column bounds from the same spawn-position policy rather than duplicating constants. Expand the X band by the maximum supported starting-ship collider reach plus 128 world units on each side.

`DevelopmentResourceFixture` creates exactly two fields: `development_resources` (`green_a`) to the left of that protected band, and `development_resources_green_b` (`green_b`) to the right. Give each field's bounding disc an additional 128-unit gap from the band. Their centers use the initial player's spawn Y. This protects all later rows while keeping the fields near the starting area. Validate actual spawning/restored ship shapes against the resulting obstacles before activation.

Gate the fixture through a dedicated development configuration option, independent of the hostile-spawn fixture, and host authority. Generate a fresh fixture seed on the host for each new world, with separate random streams derived from it and each field ordinal. Allow a development seed override and log the effective seed so a layout can be reproduced. Record a versioned local PRNG algorithm, sorting and draw order. Clients receive records instead of attempting to reproduce random generation. Construct the fixture before initial baseline publication and player activation.

Extend the existing in-memory restoration path to retain the fixture seed, field IDs, preset references, centers, instance identities, appearances, transforms and the next instance-ID counter, together with content identity. Restore these exact records without rerolling values or running the fixture again. Reject incompatible content rather than remapping old numeric indices to changed definitions. This is session restoration, not a new general save-game feature.

## 9. Multiplayer and readiness

The current world topology, movement buffers and initial synchronization are ship-specific. Do not store asteroid instances in ship slots or transmit stationary asteroids in the 30 Hz movement stream.

Provide a reliable asteroid baseline with an explicit protocol version. Use the following positional schemas, assigning named numeric index constants in code:

```text
Begin:       [version, session_id, baseline_id, total_instance_count, chunk_count, field_rows]
Field row:   [field_id, catalogue_preset_index, center_x, center_y, instance_count]
Chunk:       [session_id, baseline_id, chunk_index, instance_rows]
Instance:    [instance_id, field_id, catalogue_appearance_index, x, y, rotation_radians]
Ready:       [session_id, baseline_id]
```

Use the existing session identity. Instance IDs are positive, monotonically assigned within the session and independent of pool slots. Catalogue indices identify complete content entries and are distinct from family-local appearance suffixes. Increment the gameplay compatibility protocol when adding these messages; keep all payloads as arrays and scalars.

Accept `Begin` and `Chunk` only from the authenticated host; accept `Ready` only from the joining participant whose barrier it completes. Send at most 32 instance rows per chunk and admit at most 256 total instances and eight chunks. Require `chunk_count = ceil(total_instance_count / 32)`, with 32 rows in each nonfinal chunk and the declared remainder in the final chunk. Bound field rows to 128 with at least two instances each; zero fields/chunks is valid only for an empty baseline.

Require declared per-field counts to match the collected rows, unique field/instance IDs, valid preset/appearance references, correct family/archetype membership and finite transforms. Reject unknown fields, out-of-range chunks and conflicting duplicate chunks; identical duplicates are idempotent. Ignore stale session/baseline messages. Definitions, polygons and field names are not repeated per instance. Use the existing join timeout for incomplete baselines and roll back pending records on failure.

Host, initial clients and late joiners install matching local collider instances before entering gameplay. Validate the complete baseline, prewarm pools, install all instances, then acknowledge readiness as part of the existing join barrier. Do not activate a partial baseline or send obstacles only after join completion. A world with the fixture disabled sends an explicit empty baseline that still completes this barrier. No periodic asteroid traffic is required while the field is static. Future lifecycle/mining changes can extend the protocol in their own plan.

## 10. Existing integration points

| Location under `sMPGWM.Game` | Planned responsibility |
| --- | --- |
| `Scripts/GameplayDataSystem/DefinitionStartup.cs`, `GameplayDefinitions.cs`, `GameplayCatalogueLoader.cs` | Reuse loader conventions and preserve the base snapshot; add a separate asteroid preparation entry point called during loading. |
| `Scripts/GameFlowSystem/GameFlowManager.cs` | Await asteroid preparation during loading. |
| `Scripts/GamePlaySystem/SessionInitialization.cs`, `SessionCoordinator.cs`, `SessionScope.cs` | Readiness, failure/cancellation and lifetime ownership. |
| `Scripts/GamePlaySystem/GameSessionFactory.cs` | Construct runtime/fixture before activation and initial baseline publication. |
| `Scripts/GameConfigSystem/GameConfig.cs`, `Scripts/NetworkSystem/Compatibility.cs` | Final content compatibility publication. |
| `Scripts/WorldSystem/GameWorld.cs`, `NewWorldState.cs`, `RestoredWorldState.cs` | Asteroid ownership, spawn clearance, cleanup and agreed restoration behavior. |
| `Scripts/NetworkSystem/NetworkManager.cs`, `SynchronizationCoordinator.cs`, `WorldTopology.cs` | Dedicated asteroid baseline and readiness, separate from ship movement. |
| `Scripts/CollisionSystem/CollisionLayers.cs`, `Scripts/ShipSystem/ShipController.cs`, `Scenes/game/game_objects/ship.tscn` | Ship/asteroid collision and movement verification. |

Place new asteroid production code under `Scripts/AsteroidSystem/`, matching namespaces and one primary type per file. Prefer arrays, straightforward loops and stable numeric references; avoid LINQ and recurring allocations in frame/tick paths.

## 11. Implementation sequence and acceptance

| Step | Deliverable | Acceptance evidence |
| --- | --- | --- |
| 1 | Typed definitions and deterministic catalogues | Current YAML loads; invalid ranges, duplicate IDs and missing/cross-archetype references fail clearly. |
| 2 | Shared extraction and collider preparation | All 208 appearances prepare; rotated/interlocked Ls isolate correctly; overlays and physics probes preserve silhouettes/cavities. |
| 3 | Cache, loading and compatibility integration | Cold/warm results agree; exported-build loading works; cancellation and late completion cannot activate stale sessions. |
| 4 | Pooled runtime and ship collision | Reuse does not rebuild assets; released nodes cannot collide; player/AI ships collide; asteroids remain fixed after initial rotation and cannot be pushed. |
| 5 | Authoritative field generation and development fixture | Exactly two fields; family boundaries, required composition, rotated footprints, agreed overlap and spawn clearance hold with bounded placement work. |
| 6 | Initial/late-join synchronization and agreed restoration | Peers install identical fields before activation; reconnect/restoration does not lose or duplicate obstacles; no static per-tick traffic. |
| 7 | End-to-end acceptance and profiling | Representative visuals approved; session cycling cleans up; active population remains within agreed memory/frame/tick budgets. |

Build minimum network lifecycle hooks alongside the runtime design so step 5 does not become an independently generated client fixture. The steps are implementation units within this plan, not permission to ship a partially synchronized multiplayer field.

Use pure tests for definitions, coordinates, selection and placement invariants; Godot integration checks for extraction, physics, resource lifecycle and exported-build behavior. Extend existing session/compatibility tests where their contracts change. Add multi-peer initial join, late join and teardown coverage. Any test-only hooks in `sMPGWM.Game` require unique `TEST-SUPPORT`/`TEST-SUPPORT-CLASS` markers and consuming test references.

Record cold/warm preparation times, longest main-thread preparation slice, peak memory, geometry counts, pool capacity/reuse and active-population cost on a named machine/engine build. Validate the default 54-64 instances and a separate 256-instance stress setup with 5 and 10 participants. The stress setup does not change the development preset or its two-field behavior.

Acceptance requires no asteroid-owned recurring managed allocations or static movement messages during steady gameplay, no collider/texture preparation on acquire/release, and no stale collision or visual state after repeated pool reuse. On the recorded reference machine, target p99 total frame/physics-step processing within 16.67 ms, including network work on every second physics step. The 33.33 ms network-tick interval is a cadence, not an additional execution budget. Record tick execution duration, cadence and jitter; compare against the same scene without asteroids to identify existing bottlenecks. If an existing baseline already exceeds a budget, record that blocker rather than claiming the target passed. Cold preparation has no invented duration guarantee; report measured timings and any loading-screen stalls.

## 12. Completion criteria

The increment is complete when both fixture fields contain the requested 27-32 stationary, randomly oriented instances; visual families and shared types resolve correctly; placement respects field bounds, overlap limits and the spawn corridor; ships collide with matching obstacles on every peer; pool reuse and session teardown are clean; and initial join, late join and restoration preserve the same authoritative population.

Record extraction/collider overlays, exported-build checks, cold/warm compatibility results and the performance evidence from section 11. Resolve failures by correcting implementation or explicitly revising and recording the affected tuning constant; do not silently relax geometric or population constraints.

Mining-range sampling, hardness behavior, depletion and resource rewards remain work for later roadmap plans. Runtime implementation was subsequently requested by the user.

## 13. Implementation evidence, 2026-11-22

The implementation now covers typed catalogues, isolated textures, bounded collider preparation and cache validation, process-pinned assets, cancellable loading, finalized network compatibility, exact session pools, authoritative placement, initial/late-join baselines and in-memory restoration. Gameplay protocol is 18. `use_dev_resource_fixture` enables the two fields when development mode and host authority are active. `dev_resource_fixture_seed` accepts an unsigned integer string; empty means a fresh seed. The host-only seed override is excluded from configuration compatibility because peers install the transmitted records.

The collider builder tries the specified tolerances and locally merges adjacent convex pieces where necessary. Local merges may add bounded area (at most twice the candidate tolerance squared per merge); every result still passes the original aggregate area, displacement, topology, outline and piece limits. This is an implementation detail of bounded approximation, not a relaxation of the collision profile.

Validation on **KISTL, Windows, Godot 4.7.2-stable official**:

- 106 focused pure catalogue, placement, baseline, cache, bounded-file, convex-overlap and lifecycle tests passed.
- 41 focused Godot tests passed, including all 208 appearances, quarter-turn ownership, L cavities, disconnected components, cache equality, package-only PNG loading, bounded YAML overrides, pool reuse and restoration/clearance rejection. Movement-path cases use real authored ship hulls and prepared asteroid shapes for player simulation, AI input/simulation and local prediction, and verify that the obstacle remains fixed. These synchronous tests do not cover rendered gameplay or latency reconciliation.
- Three-process ENet runs passed for both the populated fixture and the explicit empty baseline. A ten-player run also passed. Initial clients and late joiners installed the same 54 instances for seed 1042, with identical transforms and shared assets before activation. Sequential disconnect and teardown completed without errors. These are correctness checks, not performance measurements. The teardown tests exposed a stale radar contact draw after remote removal; the renderer now skips freed or queued contacts.
- A real Windows template export loaded all three YAML documents and schemas plus both byte-preserved PNGs with the source project removed and original PNG paths absent. All 208 appearances prepared, producing 2,837 convex pieces. This verifies asteroid export inputs and production geometry code, not the complete exported Steam gameplay flow.

Reproduce network checks with `python tools/run_asteroid_slice.py`, `--empty`, or `--players 10`. Reproduce export and collider-overlay evidence with `python tools/verify_asteroid_export.py`. The latter emits a standalone SVG contact sheet for silhouette review.

Active late-join testing exposed a valid resting contact rejected by the original any-intersection ship-clearance check. Debugger evidence captured a roughly 0.259-pixel overlap against the engine's 0.3-pixel contact allowance. Clearance now decomposes ship polygons into convex pieces and measures separating translation against each asteroid piece. It accepts only penetration within the configured engine allowance; deeper intersections still fail before activation or restoration. That setting is pinned with prepared assets and included in compatibility. The positive-overlap restoration regression and [recorded debugger evidence](evidence/asteroid-late-join-contact.json) cover this correction.

Measured preparation using an empty cache followed by the same cache (synchronous test yields; no rendered loading-screen timing):

| Measurement | Cold | Warm |
| --- | ---: | ---: |
| Total preparation | 3,011.74 ms | 2,472.96 ms |
| Cache hits | 0/208 | 208/208 |
| Longest appearance | 40.01 ms | 27.04 ms |
| Longest cooperative slice | 52.18 ms | 37.96 ms |
| Definition loading | 51.64 ms | 37.83 ms |
| Longest PNG decode/hash stage | 8.35 ms | 8.39 ms |
| Texture pixel storage | 5,767,168 bytes | 5,767,168 bytes |
| Peak accounted buffers | 13,852,269 bytes | 13,852,269 bytes |

Both paths produced identical content checksums and geometry (2,837 pieces, 13,033 convex vertices). Accounted buffers are an admission estimate, not total process or engine memory. The 4 ms preparation-slice target is **not met**: bounded work yields between appearances/stages, but synchronous validation and geometry still produce longer slices. No geometry limits were weakened to improve timings.

The full test suite was attempted: 888 tests passed and 31 failed. Failures include the existing missing `tool_fixture` equipment test and the JSON Schema library's 1,000-validations/hour quota. The focused asteroid run is green; the full suite is not.

### Short headless performance comparison

The staged performance harness now accepts `--asteroids empty|fixture|stress256`. The stress setup adds separate presets in its temporary project and generates eight 32-instance fields; it does not modify production presets or the two-field development fixture. All modes use seed 42, development mode, the Info configuration setting, Release builds and local ENet peers. The existing logger still emitted Trace/Debug messages; this behavior was the same across cases and was not changed for the measurements. The empty mode still prepares the shared catalogue, isolating the cost of active instances rather than removing preparation from the comparison.

Measurements on Kistl (Windows 11 build 26200, AMD64 Family 25 Model 97 Stepping 2, 16 logical processors, Godot `4.7.2.stable.mono.official.ed1daf0bf`, .NET SDK 10.0.100) used one 60-second run per case. The reported window is globally aligned seconds 30–60. All peers were headless on the same machine, so these are short CPU/physics observations, not rendered-frame, remote-network or full 180-second acceptance measurements.

| Successfully completed case | Asteroids per peer | Host process monitor p99 | Host physics monitor p99 | Host synchronization step p99 | Host publication interval p99 | Publication cadence |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 5 players, empty | 0 | 8.949 ms | 7.251 ms | 0.521 ms | 33.677 ms | 30.000 Hz |
| 10 players, empty | 0 | 9.504 ms | 6.767 ms | 0.751 ms | 33.826 ms | 30.000 Hz |
| 5 players, development fixture | 60 | 11.576 ms | 6.682 ms | 1.024 ms | 33.757 ms | 30.000 Hz |
| 10 players, development fixture after contact fix | 60 | 13.606 ms | **22.737 ms** | 1.501 ms | 33.734 ms | 30.000 Hz |
| 5 players, stress after contact fix | 256 | 9.348 ms | **35.129 ms** | 1.044 ms | 33.680 ms | 30.000 Hz |
| 10 players, stress after contact fix | 256 | 13.223 ms | **20.162 ms** | 1.224 ms | 33.683 ms | 30.000 Hz |

Process/physics columns are percentiles of polled Godot engine-monitor values, not independent per-frame or per-step measurements. The fixture10 trace repeats the same 22.737 ms physics value for 60 polls from 33.093 to 34.076 seconds, demonstrating roughly one-second refresh intervals. Godot also documents delayed updates for built-in [Performance monitors](https://docs.godotengine.org/en/latest/classes/class_performance.html). Synchronization-step durations use a separate Stopwatch measurement on every callback; fixture10 has a 1.501 ms p99 and a 22.591 ms maximum. These monitor excursions warrant further measurement; independent total frame/physics p99 remains unverified.

The host's asteroid-baseline send scope recorded zero calls after warmup in these cases. Whole-process allocation remained nonzero (338,125 bytes/second for the 5-player empty case and 393,380 bytes/second for its populated counterpart); this includes the game and instrumentation and does not establish asteroid-owned zero allocation. Separate pool tests cover reuse without asset rebuilding. The fixture's 5-player exit also emitted channel-send and ObjectDB/resource warnings in the performance harness, so this run does not establish clean teardown.

The first populated 10-player run failed its final client's join because clearance validation rejected an existing replicated ship intersecting asteroid 37. Its host physics monitor p99 was 29.537 ms, above the 16.67 ms target, but the incomplete participant set makes it unsuitable as a successful 10-player comparison. The first 256-instance stress run similarly rejected several clients against asteroid 54 and stopped before the 10-player case. These failures are retained as evidence and are not counted as performance passes. After clearance validation was aligned with the pinned physics contact tolerance, the 10-player fixture and both 256-instance reruns completed on all peers. Their host physics monitor p99 values remained above budget; performance acceptance is **not established**. Pooled client process/physics monitor p99 was 10.193/7.158 ms for fixture10, 22.913/16.435 ms for stress5, and 24.578/0.898 ms for stress10. The direct synchronization-step maxima were 34.851/20.005 ms in stress5/10, although their direct step p99 stayed below 16.67 ms. Channel-send and ObjectDB/resource exit warnings also remain in this performance harness. No asteroid-baseline sends occurred after warmup in the successful stress runs.

Commands used (separate output directories for each mode):

```text
python tools/run_performance_matrix.py --output docs/measurements/asteroids-performance-20261122/empty-v2 --players 5 10 --repeats 1 --seconds 60 --scenario active --configuration Release --asteroids empty
python tools/run_performance_matrix.py --output docs/measurements/asteroids-performance-20261122/fixture --players 5 10 --repeats 1 --seconds 60 --scenario active --configuration Release --asteroids fixture
python tools/run_performance_matrix.py --output docs/measurements/asteroids-performance-20261122/stress256 --players 5 10 --repeats 1 --seconds 60 --scenario active --configuration Release --asteroids stress256
python tools/run_performance_matrix.py --output docs/measurements/asteroids-performance-20261122/fixture-tolerance --players 10 --repeats 1 --seconds 60 --scenario active --configuration Release --asteroids fixture
python tools/run_performance_matrix.py --output docs/measurements/asteroids-performance-20261122/stress256-tolerance --players 5 10 --repeats 1 --seconds 60 --scenario active --configuration Release --asteroids stress256
python tools/summarize_performance.py docs/measurements/asteroids-performance-20261122
```

Local evidence is under `docs/measurements/asteroids-performance-20261122/`: each case retains its manifest, staged source archive, build log, per-peer workload validation, raw CSVs and engine logs; the parent directory contains `summary.json` and `summary.md`. Measurement directories are git-ignored. The `empty/` attempt retains the initial harness build failure caused by stale property names; `empty-v2/` is the corrected, completed baseline. Engine identity hashing changed between staged snapshots without changing prepared geometry; each manifest records the exact measured source.

Remaining acceptance work includes visual approval of the overlays, rendered player/AI collision and prediction acceptance, clean teardown in the performance harness, independent total frame/physics-step timing, and the full-duration frame/tick/allocation performance matrix. Static asteroids have no per-frame scripts or periodic movement messages, but that code structure alone does not establish measured zero-allocation or p99 budgets.
