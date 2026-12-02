# Automated asteroid collider preparation during game initialization

Superseded by [Asteroid fields initialization and runtime plan](asteroid-fields-initialization.md). This document is retained as historical collider-design context; use the consolidated plan for current definitions, scope and implementation decisions.

Status: implementation plan only. Written 2026-11-21. No game implementation or collider acceptance testing is claimed by this document.

## 1. Outcome and scope

Prepare simplified asteroid colliders automatically from the supplied PNG atlases and their JSON frame maps during the game's existing session-loading phase, before world construction and network startup. The first load generates missing collider data; subsequent loads validate and reuse a content-addressed disk cache and an immutable in-process catalogue.

The user intends to provide three generated batches for harvestable asteroids. Register those assets explicitly; do not discover inputs by scanning the workshop's mutable `batches/` directory. A batch can supply a normal atlas, a compound atlas, or both. The implementation must not hardcode three as a limit or treat three batches as necessarily three PNGs.

The result should retain the large rock silhouette and meaningful indentations while ignoring small details, comparable to the simplified polygon colliders already authored for ships. No manual tracing is required for ordinary assets. Bad inputs and exceptional silhouettes produce actionable diagnostics rather than an invisible, missing, or unexpectedly oversized collider.

This work covers asset registration, extraction, mask processing, polygon generation, convex decomposition, caching, loading readiness, and a reusable collider attachment interface. It does not implement asteroid population placement, mining rewards, resource depletion, networking of asteroid instances, fragmentation, or changing collision geometry while mining. Those features consume the prepared catalogue later. Existing ship colliders and the Universe Workshop remain unchanged.

Baseline planning choices:

- Use the displayed asteroid's alpha silhouette, with controlled simplification. A separate plain-rock-only collision mask is an optional future input, not something to infer from material names or missing source images.
- Normal atlas frames are separate available static appearances. Prepare each registered frame's collider; an instance selects one appearance. Rotating that entire 2D object requires no regeneration. Animated 3D-tumble frame switching and its physics policy are outside this increment.
- Generate one solid asteroid represented by several convex pieces when needed. Preserve large concavities, particularly a triplet's empty corner. Never replace an entire L-shaped asteroid with one convex hull.
- Run preparation on both host and clients so local movement and presentation can use matching geometry. The host remains authoritative for hits and harvesting outcomes.

## 2. Existing integration points

Paths below are relative to the repository root. They were inspected for this plan; new names are proposals.

| Existing location | Current behavior and planned integration |
| --- | --- |
| `sMPGWM.Game/Scripts/GameFlowSystem/GameFlowManager.cs` | `BeginSessionLoading()` displays loading, yields one frame, prepares definitions, then changes scene. Await asteroid preparation before the scene change. Preserve navigation-generation and stopped-session checks. |
| `sMPGWM.Game/Scripts/GamePlaySystem/SessionInitialization.cs` and `SessionInitializationStage.cs` | Explicit readiness stages already guard construction and activation. Add asset-preparation/readiness stages and actual per-asset progress. |
| `sMPGWM.Game/Scripts/GamePlaySystem/SessionCoordinator.cs` and `SessionScope.cs` | Own failure, stop and cleanup. Tie preparation cancellation and session-owned resources into that lifetime. |
| `sMPGWM.Game/Scripts/GamePlaySystem/GameSessionFactory.cs` | Constructs the world and network; activation waits for synchronization and local bindings. Require a prepared asteroid catalogue before construction. |
| `sMPGWM.Game/Scripts/GameplayDataSystem/DefinitionStartup.cs` and `GameplayDefinitions.cs` | Definitions and their immutable checksum are prepared by an autoload before session loading. Do not silently mutate that published definition snapshot. |
| `sMPGWM.Game/Scripts/GameConfigSystem/GameConfig.cs` | `GameDataChecksum` currently exposes the definition checksum. Add explicit final content-compatibility preparation as described in section 8. |
| `sMPGWM.Game/Scripts/NetworkSystem/Compatibility.cs` and `NetworkManager.cs` | Compatibility has a fixed positional payload; `CreateNetwork()` captures it before transport setup. Collider compatibility must already be finalized. |
| `sMPGWM.Game/Scripts/CollisionSystem/CollisionLayers.cs` | An asteroid layer already exists and is included in Hitscan. Reuse these definitions. |
| `sMPGWM.Game/Scripts/ShipSystem/ShipFactory.cs` | Copies authored ship polygons into `CollisionPolygon2D`. Keep this path unchanged. |
| `tools/asteroid_generator/atlas.py`, `compound_atlas.py`, `compound_packing.py` | Define normal atlas schemas 1/2 and compound schemas 1/2/3, including rotated interlocking cell ownership. Port the extraction contract into C#; do not invoke Python or Blender at game startup. |

There is no production asteroid factory in the inspected scripts. Do not assume that physics shapes alone integrate asteroids with existing ship-specific combat or targeting code. Provide an attachment contract and a Godot test fixture here; connect actual asteroid gameplay in its own increment.

## 3. Asset registration and input contract

Add a validated asteroid asset catalogue through the existing definition-loading conventions, with a default configuration under `res://` and explicit user/mod overrides consistent with the project's loaders. Each registered atlas entry contains:

- A stable, namespaced pack ID and atlas ID, independent of filesystem location and display name.
- Explicit image and metadata references, resolved inside the registered asset root.
- A collision-profile ID and registered render/physics scale definitions.
- An optional explicit frame selection; otherwise all validated frames are prepared.

Do not invent the three final batch paths in code or in this plan. Register the user's selected completed exports when they are supplied. Do not rewrite their PNG/JSON files. Unregistered exports are ignored. A registered required atlas that is missing or invalid prevents session readiness; an intentionally empty catalogue is valid until asteroid content is enabled.

Use separate readers selected by `kind` and `schema_version`:

| Input | Extraction and identity |
| --- | --- |
| Normal schema 1 | Square frame size from `frame_size`; extract each declared frame rectangle. Identity includes pack/atlas, material identity, asteroid index and frame index. |
| Normal schema 2 | Use `frame_width` and `frame_height`; otherwise the same. |
| Compound schema 1/2, `kind: compound_asteroid_atlas` | Legacy reserved rectangles; extract the whole declared rectangle. Preserve the historical file's identity and provenance even if it used older cross-index grouping. |
| Compound schema 3 | Extract only `local_occupied_cells` into a transparent frame-sized canvas. Cross-check absolute `occupied_cells` and `rotation_degrees`. Rectangles can overlap; owned cells cannot. Identity includes pack/atlas and compound/frame IDs. |

Validate metadata types, supported versions, finite numbers, dimensions, frame counts, unique identities, grid alignment, rectangle bounds, cell uniqueness, allowed rotations, counts and cross-references before allocation. Reject unknown schema/packing versions instead of treating them as legacy rectangles. Use material ID where present; the legacy variant fallback is confined to legacy readers. Display labels are not unique identities.

Keep the workshop limits as initial per-atlas admission limits: 8192 pixels per side, 16,777,216 pixels and 4096 frames. Also cap total registered frames, decoded bytes, metadata bytes, vertices and generated shapes across all atlases, with checked arithmetic. Choose and document total limits after measuring the three supplied batches; a per-atlas limit alone is insufficient for modded content.

### Packaged and headless input availability

The collider source must be CPU-readable without GPU readback. Establish a raw PNG-byte asset path included explicitly in the exported game, together with the JSON and catalogue. If Godot's imported-resource packaging removes the original PNG, package a byte-preserving raw copy with a non-imported extension and an explicit export inclusion rule. Use `FileAccess` plus `Image.LoadPngFromBuffer` for that raw payload; external user assets can use the same byte path. Hash the supplied bytes, not an editor import-cache file.

Do not rely on `Texture2D.GetImage()` or an editor-only source path as the sole collider source. The Godot Image documentation distinguishes external runtime image loading from imported project resources, and non-resource metadata needs explicit export inclusion. Verify this in an exported headless build, not only in the editor. [Image](https://docs.godotengine.org/en/stable/classes/class_image.html), [ResourceLoader](https://docs.godotengine.org/en/stable/classes/class_resourceloader.html)

## 4. Shared sprite and collider coordinates

Use one canonical frame extraction for both rendering and collision preparation:

1. Decode one atlas at a time into owned CPU RGBA data.
2. Copy a normal/legacy frame rectangle, or only a schema-3 frame's owned cells. Leave all other pixels transparent.
3. Undo schema-3 packing rotation with an exact integer quarter/half-turn. `rotation_degrees` is clockwise; the inverse restores construction orientation. No interpolation or resampling.
4. Keep the full restored canvas dimensions, including transparent margins. Do not independently trim or recenter the collision mask.
5. Define the local origin at `(width / 2, height / 2)` of that restored canvas. Polygon points refer to pixel-edge coordinates; convert with `local = (point - origin) * unitsPerPixel`. Do not add an unrelated half-pixel correction.
6. Use the same canvas, origin and effective scale for the visible sprite and all convex parts. Position and world rotation are instance transforms, applied once.

A plain `AtlasTexture` rectangular crop of an interlocked triplet would also display its neighbor. The prepared visual must therefore use the same isolated image, or an equivalent cell-aware renderer. The initial implementation should create shared isolated textures for the registered appearances on graphical clients, with no texture upload on a headless host. This is a necessary visual/collider alignment step, not a change to atlas generation.

Cache geometry in canonical pixel coordinates. Prepare shared shape resources for each registered gameplay scale during loading; bake scale into vertices rather than resizing a shared physics shape when one instance spawns. Reject unsupported negative/nonuniform scales in the initial contract. Keep node transforms consistent and test non-default supported sizes.

## 5. Mask and polygon generation

### Proposed initial profile

These are starting values for the implementation and visual acceptance pass, not measured guarantees. Store the profile in versioned content and include it in cache and compatibility identities.

| Setting | Initial policy |
| --- | --- |
| Opaque threshold | Include alpha bytes `>= 128`, expressed exactly in the integer mask builder. |
| Reference size | `min(source cell width, source cell height) / 64`; use the base cell, not the compound's bounding rectangle. |
| Simplification tolerance | Start at 1.5 reference pixels; bounded candidates up to 3 reference pixels. |
| Detached specks | Remove only components at or below 4 reference square pixels and at or below 0.5% of total opaque area. Never remove the only component. |
| Enclosed holes | Treat enclosed internal holes as solid for this increment. Preserve exterior-connected cavities, especially the missing L cell. |
| Outline soft targets | About 12 vertices for a single, 24 for a double, 32 for a triple; targets may be exceeded within hard limits to preserve shape. |
| Hard complexity limits | Initially 64 outline vertices per asteroid, 16 convex parts and 128 total convex-part vertices. Validate these against supplied assets and physics profiling. |
| Boundary/area error | No boundary displacement beyond 3 reference pixels; initially no more than 3% added area or 5% removed area relative to the cleaned mask. Preserve required connectivity and occupied lobes. |

Convert reference lengths/areas to pixel units with a documented rounding rule. Use a fixed sequence of candidate tolerances; never change the accepted result based on machine speed, thread completion order or a time budget.

### Processing sequence

1. Build a binary mask from the isolated frame's alpha. Reject empty required frames. Keep the original mask for error measurements.
2. Label connected components with a fixed connectivity rule and deterministic scan order. Remove only permitted specks. Retain significant separate components as separate outlines in one asteroid; do not connect them with an invisible bridge.
3. Flood-fill exterior transparent space, then fill enclosed holes. Flood filling must not fill an L notch or a channel connected to the exterior.
4. Trace outer contours and simplify them. Use Godot `BitMap.OpaqueToPolygons` behind an engine adapter; it combines marching squares and Ramer-Douglas-Peucker simplification. Test exact C# behavior against the project's pinned Godot 4.7.2 build. [BitMap](https://docs.godotengine.org/en/stable/classes/class_bitmap.html)
5. Remove duplicate/collinear points and validate at least three distinct vertices, nonzero area, finite coordinates and no self-intersections. Normalize winding and start vertex. If quantizing to 1/16-pixel coordinates for canonical serialization, validate again after quantization.
6. Check error by rasterizing the candidate union against the mask, supplemented by boundary-distance checks. Require the large exterior cavity and each significant lobe to survive. Soft targets do not justify violating those constraints. Optional smoothing/morphological opening should remain disabled initially; adding it later requires a versioned topology-preservation policy.
7. Decompose valid concave outlines once using `Geometry2D.DecomposePolygonInConvex`. Validate returned pieces for convexity, finite/nondegenerate coordinates, complexity and equivalent covered area. Cache the pieces so spawning never repeats decomposition. [Geometry2D](https://docs.godotengine.org/en/stable/classes/class_geometry2d.html)
8. Canonicalize outline/component/convex-part ordering and serialize exact numeric arrays. Preserve useful diagnostics: original and final point counts, convex-part count, error metrics, rejected candidates and final tolerance.

Tiny connected protrusions are primarily removed through bounded contour simplification. Large ore or crystal protrusions remain physical unless an explicit profile or dedicated collision mask says otherwise. Automatically substituting a plain variant would not be reliable for compound selection and placement.

If simplification produces an invalid polygon, retry a deterministic lower tolerance, including the unsimplified contour if it fits the hard limits. If no candidate is both geometrically acceptable and within budget, fail preparation with pack/atlas/frame identity and a suggested profile adjustment. Never silently fall back to a bounding rectangle, whole-object convex hull, empty collider or uncontrolled unbounded polygon.

## 6. Collider resources and runtime consumption

Publish an immutable catalogue of stable appearance IDs, canonical frame dimensions/origin, outlines, convex vertex arrays and content hashes. Publish shared textures and `ConvexPolygonShape2D` resources on the main thread for supported scale definitions. Consumers must treat these resources as immutable.

Provide an `AsteroidColliderFactory` that attaches prepared convex shapes to a caller-supplied `CollisionObject2D`, using one `CollisionShape2D` per convex part initially. This permits actual performance measurement and explicit reuse of already-decomposed shapes. Retain outlines for debugging; do not use `CollisionPolygon2D` to redo decomposition at each spawn.

The later asteroid runtime chooses the body type according to motion: stationary obstacles can use `StaticBody2D`; moving asteroids require the appropriate moving body design. Do not decide mining behavior or moving-body semantics solely from the asset shape.

Attachment must be transactional: no partially collidable asteroid becomes visible/active. Unknown appearances or unprepared scales are errors. Creation may allocate per-instance nodes, but there is no image decoding, contour tracing, cache I/O or decomposition in spawn, render-frame or 30 Hz network-tick paths. Pool runtime instances later only if measurements justify it.

## 7. Initialization, scheduling and lifetime

Extend the current session path to:

```text
Created -> PreparingDefinitions -> DefinitionsReady
        -> PreparingAsteroidAssets -> AsteroidAssetsReady
        -> Constructing -> AwaitingSynchronization -> Binding -> Ready
```

`Construct()` requires `AsteroidAssetsReady`, including an explicitly prepared empty catalogue. `GameFlowManager.BeginSessionLoading()` awaits asset preparation before `ChangeScene()`. A warm in-process catalogue still passes through the readiness check; it is not a reason to bypass the state machine.

During preparation show stage-specific progress: validating registered atlases, verifying cache, decoding/extracting frames, generating polygons, creating resources and finalizing compatibility. Include `completed / total` appearances. Loading must keep repainting and cancellation must remain available.

Begin with one bounded preparation job. Pure byte-mask processing, hashing and cache I/O can operate on owned worker buffers. Keep engine geometry calls behind an adapter and execute them on the main thread in bounded batches unless their safe isolated use on the pinned engine is established. Always keep active scene-tree mutation and visual/physics resource publication on the main thread; do not wrap arbitrary Godot operations in `Task.Run`. [Godot threading guidance](https://docs.godotengine.org/en/stable/tutorials/performance/thread_safe_apis.html)

Yield between assets/bounded batches and measure the longest indivisible engine call. Start with a 4 ms cooperative main-thread slice target; this cannot preempt an individual native tracing call. If measured stalls are unacceptable, move proven-safe isolated work to one worker or implement a pure-data alternative; do not claim responsive loading merely because a task is `async`.

Use cancellation tokens and a preparation/navigation generation. Recheck cancellation, current session identity and generation after every await and before cache/resource/catalogue publication. Stale completions must not change the scene, activate a stopped session, publish partial content or replace a newer snapshot. Failure releases temporary images, buffers and unpublished resources and uses the existing session-failure path.

Validated in-process asset snapshots can outlive individual sessions and be reused for the same content identity. Keep their ownership separate from scene-node ownership. If another session requests the same ongoing preparation, join it safely or wait for cancellation to finish; do not start competing resource publishers. Changed assets require a fresh immutable snapshot at a loading boundary, never live mutation during a session.

Pin the configured content snapshot for the process by default. External file edits take effect after restart or an explicit content-refresh operation at a loading boundary; ordinary session re-entry may reuse the pinned snapshot without probing disk. An explicit refresh repeats source verification and compatibility finalization before any new network session.

Headless execution uses process-frame scheduling rather than render-frame signals and does not create rendering resources. Both host and client still prepare the same canonical geometry.

## 8. Cache and multiplayer compatibility

### Persistent cache

Use a proposed location such as `user://cache/asteroid-colliders/<content-hash>/`, outside configuration overrides. Cache plain versioned data, not scene nodes or opaque process-specific resource handles.

The key includes verified image bytes, relevant atlas metadata and extraction/rotation contract, selected-frame identities, collision profile, mask/contour/decomposition algorithm versions, coordinate convention, engine/physics-backend identity where applicable and canonical numeric format. The prepared geometry has its own checksum. Timestamps, absolute paths, cache availability and generation duration are excluded.

Relocation invariance means moving an unchanged installation or pack root while keeping its logical registration references unchanged. Editing a registered path inside definition YAML may still change the existing definition checksum; do not promise compatibility invariance for arbitrary configuration edits.

Read and hash source inputs during preparation even on a disk-cache hit; a cache must not make missing/changed assets look valid. Validate cache schema, lengths, finite values, bounds, convexity, counts and checksum before using it. Corrupt/incompatible cache entries regenerate from valid source inputs. An unavailable cache directory permits in-memory generation with a diagnostic; a missing source asset does not.

Publish through unique staging paths and atomic rename only after complete validation. Concurrent game processes may share `user://`; writers must never expose partial entries or overwrite an incompatible entry. A losing writer validates the published winner. Treat interrupted staging files as incomplete, never as hits. Cache writes must not be necessary for loading success.

Load one source atlas at a time and release large decoded images after extracting/preparing its selected frames. Reuse work buffers; keep only needed geometry and shared visuals. Set an explicit memory budget before accepting a large mod catalogue.

### Compatibility snapshot

Existing definition checksums are already immutable when session loading begins. Introduce an explicitly finalized combined content digest containing the existing definition checksum, the stable asteroid catalogue/profile/input digests, and the canonical prepared geometry digest. Keep the original definition snapshot unchanged.

Separate the initial base-definition readiness check from final `GameConfig.EnsureCompatibilityData()`: the latter must succeed only after asset preparation and combined compatibility publication. This avoids a circular requirement where asset preparation requires a digest that itself requires prepared assets.

Finalize once before `NetworkManager.CreateNetwork()` captures `Compatibility.Payload()`, and expose the final digest through the existing gameplay-data compatibility field. Preserve the positional payload shape unless a separate protocol change is explicitly needed. Steam lobby publication and LAN/Steam handshakes must use the same finalized snapshot. Audit every compatibility read so no caller can advertise the old base-only checksum as complete content identity.

Verify cold and warm preparation produce the same canonical output hash. Do not assume Godot physics is deterministic across platforms merely because inputs match: include relevant engine/algorithm identity and compare prepared geometry. A mismatch is a clear content-compatibility rejection before gameplay, not a reason to silently accept different colliders or transfer cache files from an untrusted peer.

Future asteroid instance messages reference stable catalogue numeric indices and instance indices. Network data remains arrays and scalars with predefined positional schemas; do not transmit polygon dictionaries or atlas field names per spawn/tick. No new asteroid instance protocol is required by collider preparation itself.

## 9. Proposed implementation units

Place new production code under `sMPGWM.Game/Scripts/AsteroidSystem/`, with one file per class/enum/record and matching namespaces. Suggested units, to be kept small or combined only where responsibilities genuinely coincide:

| Unit | Responsibility |
| --- | --- |
| `AsteroidAtlasDefinition` / `AsteroidCollisionProfile` | Validated registration and generation policy. |
| `AsteroidAtlasReader` | Normal/compound schema readers and canonical stable frame descriptions. |
| `AsteroidFrameExtractor` | Cell-aware RGBA extraction, inverse rotation and shared origin contract. |
| `AsteroidCollisionMaskBuilder` | Thresholding, components, hole policy and geometric error checks. |
| `AsteroidColliderGenerator` | Engine-adapted tracing, simplification validation and convex decomposition. |
| `AsteroidColliderData` / `PreparedAsteroidCatalogue` | Immutable numeric geometry and finalized asset snapshot. |
| `AsteroidColliderCache` | Bounded validated reads, content keys and atomic concurrent publication. |
| `AsteroidAssetPreparation` | Async lifecycle, progress, cancellation, resource publication and digest. |
| `AsteroidColliderFactory` | Attach prepared immutable shapes with no generation work. |

Extend existing definition/schema wiring, loading stages, compatibility exposure and tests deliberately. Prefer `var`, arrays and straightforward loops; avoid LINQ and recurring per-frame/per-tick allocations. Do not refactor unrelated systems as part of this increment.

## 10. Implementation order

1. Capture small atlas fixtures from the actual schema contracts, including schema-3 overlapping rectangles, all supported rotations and rectangular cells. Define canonical frame identity/origin and the registration/profile schemas.
2. Implement strict readers and shared frame extraction. Prove isolated RGBA matches the workshop's `extract_compound_frame(..., restore_orientation=True)` before attempting polygon generation.
3. Implement masks, contour generation, validation, convex decomposition and deterministic output ordering. Add diagnostic overlays and tune the proposed profile against representative single/double/triple assets.
4. Implement validated content-addressed cache and process-local snapshot ownership. Prove cold/warm and concurrent-start equivalence.
5. Integrate the awaited loading phase, progress, cancellation/failure behavior and final compatibility digest. Keep network/world construction gated.
6. Add main-thread shape/texture publication and the attachment interface. Exercise actual physics queries and visual alignment in a fixture without introducing mining gameplay.
7. Register the three selected batches, verify exported/headless loading, benchmark the full content set and record acceptance evidence. Tune limits from evidence rather than silently weakening silhouette guarantees.

## 11. Tests and acceptance evidence

### Input, extraction and geometry

- Normal schemas 1/2 and compound schemas 1/2/3; square, portrait and landscape cells; duplicate/missing/out-of-bounds/malformed metadata and unknown schema rejection.
- Interlocking triplet neighbors never enter either the visible isolated sprite or its collider. Test all valid packing rotations with asymmetric colored fixtures and byte-exact inverse extraction.
- Correct centered origin and scale, including odd dimensions, transparent padding, non-default supported sizes and nonzero world rotation. Check pixel edges versus centers explicitly.
- Empty alpha, antialiased edges around the exact threshold, isolated specks, significant disconnected components, enclosed holes, narrow connecting necks, thin decorations and the missing L corner.
- Invalid simplification, self-intersection, zero-area geometry, quantization damage, failed convex decomposition and hard-budget failures produce explicit diagnostics. No silent convex-hull bridge or missing collider.
- Ray queries through the L corner miss; queries through each lobe hit. Compare the union of convex parts with the accepted outline. Verify collisions on the existing asteroid layer and a simple moving-body probe; do not assume ship-specific combat now accepts asteroid targets.

### Cache, lifecycle and compatibility

- A cold load generates once; disk-cache warm load does not trace/decompose; same-process reuse does not reread/rebuild unchanged session assets unless an explicit content-refresh boundary requires it.
- At a fresh load or explicit refresh, a PNG alpha change, metadata cell/rotation change, profile change or algorithm/engine change invalidates the correct identity. Relocation of an unchanged install/pack root and cache presence do not affect compatibility.
- Invalid/truncated cache regenerates; missing required source fails; unwritable cache still allows valid in-memory loading. Concurrent writers and crash leftovers never yield partial ready data.
- Cancellation during each stage, return-to-menu, repeated start/stop, disposal and a late completion cannot activate a stale session. No world/network construction before assets and compatibility are ready.
- Matching host/client cold/warm combinations have identical digests; changed geometry/profile is rejected before gameplay. Existing LAN and Steam compatibility paths retain positional schemas.

Extend existing `sMPGWM.Tests/GamePlaySystem/SessionInitializationTests.cs`, `GameSessionFactoryTests.cs`, `FileLoader/DefinitionPreparationTests.cs`, `NetworkSystem/CompatibilityTests.cs` and `ConcurrentStartupTests.cs`. Definition-preparation tests currently assert exact manifest input conventions; update intentionally if the design changes them. Put pure schema/coordinate/cache tests under `sMPGWM.Tests/AsteroidSystem/`; use the existing Godot integration runner for image APIs, decomposition, exported/headless behavior and physics queries.

Any test-only hooks in `sMPGWM.Game` require the repository's unique `TEST-SUPPORT` or `TEST-SUPPORT-CLASS` markers with fully qualified consuming test classes/script paths. No markers are needed inside `sMPGWM.Tests`.

### Visual and performance evidence

- Produce a contact sheet of original images with outlines and convex-piece overlays for the three batches; inspect representative plain, ore, crystal, single, double and triple cases, plus every flagged exception.
- Record cold preparation time, disk-warm time, same-process reuse time, worst main-thread slice, peak memory, source/frame counts, cache hit/miss counts, and outline/convex-part distributions on a named machine and engine build.
- Prove there is zero collider-generation/cache work in the 60 FPS gameplay loop and 30 Hz network tick. Profile the intended active asteroid population separately; efficient preparation does not by itself guarantee cheap collision simulation. Choose a population stress target during gameplay integration rather than equating sprite count with active body count.
- Run a fresh exported game with an empty cache and a headless host. Passing only in a source checkout is insufficient.

Completion means every registered required appearance has validated, reusable collider data before session readiness, sprites and colliders remain aligned despite atlas packing, cache/compatibility behavior is reproducible, and the evidence above is recorded. It does not imply that harvestable asteroid gameplay or fragmentation has been implemented.
