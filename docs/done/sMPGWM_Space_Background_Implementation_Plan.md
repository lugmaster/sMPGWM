# sMPGWM space background replacement plan

Status: background replacement implemented on 2026-11-19. Gameplay chunks, world persistence, seed replication and disk caching remain deferred. The design and scope below are retained for reference; implementation details and validation follow here.

## Implemented behavior and configuration

- `ParallaxMotion.cs` owns camera mapping, draw slots, background-only cache scheduling, uploads and cleanup. `ParallaxMotion.Baking.cs` is another part of the same class and contains the deterministic CPU baker. Existing construction in `GameSessionFactory` uses the new implementation automatically.
- `ParallaxMotionConfig.cs` owns tuning, work/memory limits, immutable layer defaults, quality presets and stable generation identity. Set `Config` and optional `WorldSeed` before adding the node to the tree. They cannot change while the instance is active. `SetWorldOrigin(long x, long y)` supplies an optional absolute origin in whole world units; the existing flight scene uses zero.
- Five independent layers share a cheap premultiplied-alpha sampling shader in `assets/world/parallax/baked_layer.gdshader`. All layers, including haze, currently render behind gameplay. No background animation or above-gameplay haze path is included.
- The default seed is fixed. Clouds use 2048-world-unit tiles; the sharper starfield uses 512-world-unit tiles. Both use 32-pixel coarse interiors and 256-pixel detail interiors with globally sampled gutters. Linear filtering is used without mipmaps. Low uses 128-pixel detail and disables haze; High uses 512-pixel detail.
- Initial coarse coverage is prepared synchronously during `_Ready`, before the scene is shown. Subsequent bakes run on at most two workers. Coarse visible coverage and prefetch are prioritized ahead of detail. Main-thread uploads are limited to two textures and 2 MiB per frame by default.
- Coarse textures remain resident alongside detailed textures. A whole visible layer changes resolution together to avoid seams between different bake resolutions. On an uncached teleport, the last complete screen is held until destination coarse coverage is ready; a resize scales that retained view. This can briefly pause background motion, without blocking simulation or exposing gaps.
- The cache has 384 slots and a conservative 128 MiB default byte budget, including coarse/detail residency and transient bake/upload reserves. High reserves 448 MiB. The supported visible footprint must fit half the slots so that an entirely different destination can be prepared alongside the displayed view. Unsupported footprints/coordinate ranges retain the complete view and warn once, rather than attempting unbounded allocation.
- The camera is sampled through its viewport canvas transform in late `_Process` (configured priority 1000), after normal camera processing. Background work is independent of physics/network ticks. Worker jobs only capture immutable data and are canceled on teardown; no job can install into another session.
- Public diagnostics are `IsCoverageReady`, `ResidentTileCount`, `PendingBakeCount`, and `CachedTextureBytes`. The last value reports actual cached texture payload, not all driver/native allocation overhead. Cache contents are private to an immutable seed/config instance, so identity cannot collide across worlds.

### Verification commands

`dotnet test sMPGWM.Tests/sMPGWM.Tests.csproj --verbosity minimal`

`dotnet test sMPGWM.Tests/sMPGWM.Tests.csproj --filter FullyQualifiedName~Parallax --verbosity minimal`

The full suite passed 748 outer test cases, including the engine-test wrapper; its separate Godot report passed 513 cases. Four of those Godot cases check background lifetime, unsupported-footprint recovery, independent instances, and zero managed allocation across 256 cached updates after warmup. The normal suite also launches a separate Godot process to exercise real camera flight, zoom, teleportation, rebasing, background-worker uploads and session replacement. Long explicit stress matrices are not part of this regular suite. The existing `UiIcon.Size` compiler warning remains unrelated.

### Rendered measurements

Run `sMPGWM.Tests/ParallaxSystem/run_rendered_benchmark.ps1` after building. It stages an isolated project under the ignored root `artifacts` directory and saves JSON/captures under `sMPGWM.Tests/TestResults`. It does not start a gameplay session or use the player's settings.

Final run: `parallax-rendered-20261119-165808`, Godot 4.7.2, Debug build, D3D12 Forward+, NVIDIA RTX 4060 Ti, AMD Ryzen 7 7700, 60 FPS cap. Each phase sampled 240 frames. These are short isolated-background measurements, not a sustained full-game performance guarantee.

| Phase | 1080p mean GPU time | 1440p mean GPU time |
| --- | ---: | ---: |
| Empty baseline | 0.008 ms | 0.011 ms |
| Stationary background | 0.430 ms | 0.374 ms |
| Panning background | 0.403 ms | 0.777 ms |
| Zooming background | 0.296 ms | 0.420 ms |

Active render CPU plus setup averaged 0.092-0.142 ms. The largest active frame p99 was 17.945 ms at the frame cap; therefore this screening run does not establish that every frame meets 16.67 ms. Peak residency was 282 tiles / 74,258,112 texture-payload bytes / two pending jobs. None of the measured motion phases retained the previous view for missing coverage. Initial coarse setup took 61.146 ms in the cold 1080p case and 14.24 ms in the warm 1440p case; this cost belongs to scene loading. Both resolution captures showed visible nebula structure and sharper stars with no apparent seams. GPU power-state variation can explain non-monotonic resolution timings; use repeated Release measurements on target hardware for shipping budgets.

### Multiplayer startup smoke

The existing isolated performance harness ran five and ten local players for 30 seconds each with `--scenario active --configuration Debug --repeats 1`. Both runs exited successfully and all 15 peers completed their workload. Evidence is in `docs/measurements/parallax-network-20261119-165928`, including the shader source and SHA256 alongside the harness outputs.

Startup-inclusive host simulation-step p99 was 0.783 ms for five players and 1.143 ms for ten. In the supplemental post-join window (10-28 seconds), average publication cadence was 30.006 Hz / 30.001 Hz, with interval p99 of 33.876 ms / 34.086 ms. The five-player run had one 134.405 ms interval; the ten-player maximum was 43.367 ms. This is startup smoke evidence, not proof of spike-free sustained play. Scheduled client shutdown produced ENet send errors (three / nine respectively); logs also included ability/icon warnings, but no background or shader exceptions. No network code was changed for this work.

## Objective and decisions

Replace the internals of `sMPGWM.Game/Scripts/ParallaxSystem/ParallaxMotion.cs` with five shader-rendered parallax layers. Keep `ParallaxMotion : Node2D` as the main owner of initialization, generation, baking, caching, camera mapping, rendering, and disposal. Do not introduce a competing SpaceBackground controller.

Prioritize predictable frame time and precomputation. Bake static appearance; runtime shaders sample and composite baked textures instead of evaluating multi-octave procedural clouds every frame. An unbounded world cannot be baked in full: bake reusable inputs offline and world-specific regions ahead of visibility, retaining a bounded cache.

Interpret `ParallaxMotionConfig.class` as a C# class in `ParallaxMotionConfig.cs`, in namespace `sMPGWM.Scripts.ParallaxSystem`. All background scalar parameters, defaults, limits, algorithm constants, and shader tuning values belong there. Runtime coordinates and counters remain runtime state; ordinary indexing and mathematical identities are not configuration settings. Do not duplicate configurable defaults in shaders.

No blocking questions are needed for this plan. Default assumptions: static backgrounds, no twinkle, haze behind gameplay initially, an explicitly supplied deterministic seed, and visual equivalence rather than bit-identical final GPU screenshots across hardware.

## Current scope: endless flight without gameplay chunks

Implement and test continuous five-layer parallax while flying through the existing space scene. The gameplay chunk system is explicitly deferred: no chunk manager, gameplay chunk creation/loading/unloading, entity streaming, chunk persistence, chunk network messages, or changes to inventory ownership. The background must initialize and run without any of these systems.

The visual texture tiles described below are private rendering/cache units owned by `ParallaxMotion`. They only bound the memory and bake cost of an endless background; they are not gameplay chunks and do not determine where entities exist or which world areas are loaded. This limited visual caching remains in scope to satisfy the baking and runtime requirements.

For this milestone, use an explicit fixed development seed from `ParallaxMotionConfig` and the existing rendered camera. Keep a narrow input contract for a future world seed/version and absolute camera origin. Default that origin to zero in the current scene. Do not implement a world-wide floating-origin system, save migration, or seed replication just to test the background.

Later, the world/chunk system can supply persistent world identity and its absolute origin through that contract. This changes the source of background inputs, not the generation algorithm, shader design, or visual cache. Endless means continuous camera-driven coverage within the documented coordinate range, not unlimited precision in the existing gameplay coordinates.

## Existing integration points

- `ParallaxMotion` currently loads nebula/star textures through `GamePlayProvider`, creates two `Parallax2D` children, and fills each with a repeating 3-by-3 sprite grid. Its current sizes, depth, and scroll factors are embedded literals.
- `GameSessionFactory.Create` adds the background to `GameWorld` before adding that world to the scene tree. Preserve this ownership and session cleanup path; supply configuration and the development background identity before background initialization.
- `PlayerController` owns `LocalCamera`, updates it from ship presentation, and switches smoothing with prediction. Read the actual rendered camera/canvas transform, not just the ship position or the camera's target position.
- `GameWorld` owns entities and player sessions. Do not add generation to its simulation or the 30 Hz network loop.
- `ItemStore.cs` is a reference for explicit ownership and allocation-conscious code only. The background has no inventory dependency.
- Project rendering settings select the Windows D3D12 driver. Validate the eventual shader and texture implementation against the project's actual renderer and export configuration.
- The inspected integration points do not currently provide a world seed/background generation descriptor. Use the explicit development identity for this milestone; persistent world identity integration and dynamic gameplay chunks are future work.

## Five-layer appearance

All five layers exist, with independently configurable settings and deterministic layer salts.

| Layer, back to front | Initial parallax factor | Baked content |
| --- | ---: | --- |
| Deep space | 0.05 | Near-black color field and tiny dim stars |
| Distant nebula | 0.15 | Broad, low-contrast clouds |
| Main nebula | 0.35 | Density masks, warped filaments, colored gas |
| Starfield | 0.60 | Sparse, sharper decorative stars |
| Foreground haze | 1.15 | Faint wisps, disabled by a quality setting if needed |

These factors are config defaults, not shader literals. Factor 1 follows world translation; factor 0 is screen-anchored. Initially render every layer behind ships, effects, and UI. Config may enable an explicitly separate foreground canvas for haze later; validate combat readability before using it.

## Configuration contract

Use one validated configuration snapshot per background instance. Store fixed-size per-layer parameter arrays in the config, validate matching lengths, and prevent mutation while jobs use the snapshot. Keep all numerical defaults in this class, including:

- Layer factors, enabled flags, ordering, scales, rotations, opacity, colors and gradient stops.
- Noise frequencies, octave counts, weights, warp strengths, thresholds, density curves, salts and hash constants.
- Star density, size and brightness ranges, and haze controls.
- Tile dimensions in layer space, bake resolutions, texture format policy, filter gutters and mip policy.
- Cache memory limits, maximum resident slots, worker concurrency, queued job limits, prefetch distances, upload limits and frame-time budgets.
- Quality presets, supported zoom/viewport limits, coordinate range and precision constraints, generation version and configuration schema version.

Use an immutable runtime background descriptor for the supplied seed and generation identity. For this milestone its seed comes from the fixed development default in config; future persistent world data can override it without changing rendering. Never randomize it on initialization or tile creation. Compute reusable reciprocals, palette tables, octave weights and material parameter names once. Upload static shader parameters only at initialization or an explicit configuration change. Derived values come from config instead of independently chosen literals.

## Deterministic coordinates and future world contract

A background field is identified by world seed, generator version, and canonical appearance-config fingerprint. A cache entry additionally includes layer index, signed layer-tile coordinates, bake resolution/LOD and format. Use a specified stable hash and canonical serialization; never use process-dependent `GetHashCode`, wall-clock time, player IDs, or mutable global random state.

Deferred world integration: persist the world descriptor in new/restored-world data and distribute it through session initialization to joining clients before revealing the background. When that work is undertaken, use versioned positional arrays and scalar payloads under the repository's networking rules. Send identity/settings metadata only, never pixels or per-frame background state. Existing worlds will need an explicit stable migration default. Unknown generator versions must not silently produce a different universe. None of these persistence or network schema changes is required for the current background milestone.

Same world identity, same absolute camera position, and same appearance settings produce the same field, regardless of visit order, eviction, restart, peer, or gameplay chunk loading. Screenshot equality additionally requires equal zoom, viewport and quality. Different quality levels preserve feature positions and broad appearance while reducing detail.

Gameplay chunks and visual tiles are separate grids. A gameplay chunk position maps to absolute world coordinates; it does not select a freshly seeded isolated image. Parallax deliberately means decorative features are not fixed gameplay landmarks, and chunk coordinate alone does not define a camera-independent screenshot.

Within the background, use signed integer visual-tile coordinates plus bounded local coordinates as the canonical large-world representation. Apply floor division correctly at negative boundaries. Avoid constructing a giant float position. Define a supported coordinate range and checked overflow behavior. Preserve parallax multiplication precision using split coordinates or configured rational factors before reducing to local sampling coordinates. Pass only bounded tile-local floats to shaders. Test a supplied absolute-origin offset without implementing gameplay rebasing; a future floating-origin change must alter local presentation coordinates, never field identity. This prepares background precision but does not extend the precision of the current ship physics.

Conceptually, for each layer:

`sample = inverse_camera_basis(screen_offset) + absolute_camera_center * layer_factor`

Account for zoom, rotation, canvas transforms, viewport resizing, smoothing and camera snapping. Compute the visible tile footprint in each layer's coordinate space. Do not assume gameplay chunks currently visible are sufficient for every parallax layer.

## Baking and seamless sampling

1. Offline/build-time: bake reusable palette lookup tables and reusable noise inputs where beneficial. Record generator/config versions with baked assets. Do not tile one finished nebula image across the world.
2. World/session preparation: bake initial visible regions and a prefetch margin before revealing gameplay. Prewarm materials and upload initial textures through the loading path.
3. Streaming: generate future layer tiles from absolute field coordinates on bounded background workers. CPU workers produce pixel buffers only; scene tree changes, texture uploads and resource disposal occur on the main thread.
4. Resident rendering: shaders perform texture sampling and composition. Bake static noise, warping, density shaping, colorization and star placement into tile pixels. No continuous cloud generation or animation in the frame loop.

Define noise on a shared globally indexed lattice. Tile seeds may select deterministic features, but must not independently restart the noise field at tile boundaries. Stars crossing an edge are generated from canonical owning cells and included in neighboring gutters. Adjacent tile texel centers sample the same continuous field at consistent spacing.

Generate borders from true neighboring field samples, not duplicated edge pixels. Account for the full filter footprint at every supported mip level; independently downsampling insufficient gutters is not acceptable. Verify alpha handling and color space to prevent dark seams. Texture arrays or an atlas with protected borders are candidates; select the supported, measured option in the first rendering spike.

Cache under a bounded byte budget, including CPU buffers, queued results, GPU textures, gutters and mip levels. Pin visible tiles, prioritize near-visible jobs, coalesce duplicate requests, cancel stale generation, and evict non-visible entries. Track generation epochs so results from a previous world/config cannot install into a new session.

Prepare a deterministic coarse fallback from the same field for missing high-resolution tiles. Teleports and extreme zoom-out must not expose empty areas or trigger synchronous generation. If no destination coverage exists, prepare it behind the session/loading transition. Do not disguise cache misses by substituting unrelated random tiles. Detail transitions must preserve feature positions.

Disk caching is deferred for this milestone. A future implementation must reuse the complete versioned key, support invalidation, and remain bounded. It is an optimization, not the source of world identity.

## Runtime and ownership

`ParallaxMotion` owns fixed layer/material arrays, reusable draw slots, pending jobs and resident cache state. Private methods and nested implementation state keep orchestration here. Shaders and passive configuration/data types can live separately; do not distribute scheduling across independently processing layer nodes.

Per rendered frame: read the rendered camera transform, update changed bounded offsets, and render resident textures. Recompute coverage only when its bounds change. Avoid LINQ, new collections, task creation, node creation, texture generation, resource loads and dynamic uniform-name construction in steady state.

Bound streaming work and upload bytes per frame. Allocation during a bounded cache miss is acceptable if measured and pooled where useful; no claim of zero allocation applies to texture creation. Profile main-thread upload stalls separately from worker generation. Keep all baking off the network tick.

On session teardown, cancel work, reject late results, release owned GPU/CPU resources, and detach signals. Preserve `SessionScope` ownership conventions. Background reinitialization must not reuse state from a previous world.

## Implementation sequence and review gates

1. **Identity and configuration:** add `ParallaxMotionConfig.cs`, validation, fixed development seed, versioned background descriptor and cache-key contract. Define the future seed/absolute-origin inputs without changing startup network or restoration schemas. Add deterministic coordinate/hash fixtures.
2. **One baked layer:** replace the sprite-grid internals in an isolated development scene using a representative main nebula. Prove tile seams, camera mapping, negative coordinates, precision and bounded uploads. Measure the bake/cache approach before multiplying its cost across layers.
3. **Five layers:** add the remaining baked content and cheap shaders, independent factors, palettes, ordered composition and quality settings. Keep all constants/config defaults centralized.
4. **Bounded visual caching:** implement background-only prefetch, eviction, coarse coverage, cancellation and generation epochs. Exercise rapid motion, teleportation and cache pressure. Do not introduce a gameplay chunk system.
5. **Project integration:** retain construction in `GameSessionFactory`, wire the development descriptor and rendered camera, and replace the old texture-grid path. Demonstrate endless flight in the existing scene without a chunk service. Remove provider methods/assets only after a repository-wide reference check proves they are unused.
6. **Validation and tuning:** profile representative gameplay with 5 and 10 players, recording the background's incremental cost and network cadence. Finalize budgets in config using measurements.

Expected files: existing `ParallaxMotion.cs`; new `ParallaxMotionConfig.cs`; shader/baked-asset files under the project's established asset conventions; minimal construction/camera wiring if needed; tests under `sMPGWM.Tests/ParallaxSystem`. Separate any additional public data types into their own matching files. No gameplay chunk, world persistence, network schema, or `ItemStore` changes.

## Acceptance and performance evidence

- Deterministic fixtures cover explicit seeds, layer salts, positive/negative boundaries, visitation order, eviction/regeneration, and recreation with the same descriptor. Actual restored-world and joining-peer identity integration tests belong to the deferred world integration.
- Coordinate tests cover equivalent positions before/after rebasing and extremes of the documented supported range.
- Visual tests cover seams at all quality levels, filtering/mips, slow pan, reverse pan, fast traversal, zoom, resize, camera smoothing/prediction transitions and teleports.
- Stars remain stable and clouds remain continuous across visual tiles and arbitrary simulated world-region boundaries. No gameplay chunks need to exist for these tests. No obvious short-period repetition.
- The existing flight scene shows continuous parallax without a chunk manager or chunk lifecycle calls. Revisiting the same camera position with the same descriptor reproduces the same background.
- Teardown/restart tests catch leaked resources and late job installation.
- Record CPU/GPU frame time, p95/p99 spikes, steady-state managed allocations, bake throughput, queue depth, cache memory and upload stalls at 1080p and 1440p on named hardware.
- The full game must sustain its 60 FPS target and stable 30 Hz simulation/network cadence. Establish a measured background sub-budget before production acceptance; do not assume worker baking makes uploads free.
- Tests that require production-side support use unique `TEST-SUPPORT` or `TEST-SUPPORT-CLASS` markers and fully qualified consuming test names as required by AGENTS.md.

This work prepares a stable interface for the planned chunk system. Implementing gameplay chunk streaming, gameplay-affecting nebulae, or a full galaxy simulation is outside this replacement.
