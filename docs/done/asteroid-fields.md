# Asteroid fields

Status: implemented and locally validated. The final repository suite, mining loop, five/ten-player ENet checks, ten-player long-distance teleport acceptance, and rendered workloads pass. Multi-account Steam validation has not been performed. The user authorized implementation after accepting geometry-derived field sizing. See the evidence below for measured limits, including occasional GC/frame spikes.

## Implementation evidence (2026-12-05)

The replacement is implemented across generation, world residency, mining, whole-field regeneration, per-field admission, account discovery, and map rendering. Gameplay tuning is in `sMPGWM.Game/assets/game_data/worlds/asteroids/asteroid_fields.yml`; runtime budgets, regeneration duration, and developer reveal are in `sMPGWM.Game/config/config.cfg`. The obsolete development asteroid spawner, singular preset YAML, individual respawn, and global asteroid resource replication paths have been removed.

Field dimensions follow the sampled population and conservative authored footprints. The bundled coverage is `0.04`, with extent multipliers `1.0` in systems and `1.35` in open space. At seed 1, the three size fixtures produced radii from about 2,899 to 8,424 world units (diameters about 5,798 to 16,848), with all four arrangements kept inside each fixed envelope. These are measured examples, not fixed field dimensions.

| Size | Fields | Asteroids | Four-arrangement generation, pure C# |
| --- | ---: | ---: | ---: |
| Small | 28 | 6,654 | 2.74 s |
| Medium | 59 | 14,207 | 6.80 s |
| Large | 83 | 19,961 | 8.42 s |

The [generation method and limitations](evidence/asteroid-fields/method.json) accompany the [small](evidence/asteroid-fields/small.svg), [medium](evidence/asteroid-fields/medium.svg), and [large](evidence/asteroid-fields/large.svg) previews. These generation-only measurements exclude native physics and rendering. Separate Godot tests validate actual station/hub and player/agent spawn reservations for all three universe sizes.

The five carried-forward findings are addressed: ship geometry is decomposed locally and cached, invalid geometry blocks replacement, unchanged activation returns before cleanup, population/mining/native admission is staged with rollback, local and network paths share `AsteroidPopulationValidator`, and independent mining seeds use world/field/generation/slot identities. Regression tests also cover adjacent-chunk hull overlap, duplicate IDs owned by depleted fields, oversized envelopes, and agents that have not spawned yet when loading budgets are checked.

Configured ceilings are 24,576 pooled bodies, 393,216 native shape nodes (16 slots per shell for bundled appearances), and 256 MiB of retained arrangement records. Capacity grows incrementally; these ceilings are not startup allocations. Measured maximum-population ten-observer cache demand was at most 20,250 bodies for the sampled layouts. Loading checks the actual generated layout and configured agent population and fails explicitly if its conservative bound exceeds the configured capacity.

The [native component and reuse run](evidence/asteroid-native-reuse-final/report.json) prepared 22,500 bodies / 360,000 shape nodes across 30 fields in 26.78 s at the configured 1 ms preparation budget. Native static memory increased by about 1.15 GiB and process working set by about 1.33 GiB. Across 1,200 post-readiness samples, native physics p99 was 0.82 ms, asteroid bookkeeping p99 was 0.023 ms, and idle asteroid bookkeeping allocated zero managed bytes. Three simultaneous whole-population regeneration cycles retained exactly 22,500 bodies and 360,000 shape nodes. Their maximum synchronous asteroid steps were 9.40 / 8.10 / 5.54 ms, down from 1.03–1.22 seconds before bounded retirement. Full replacement preparation took 15.2–15.8 s per cycle; affected fields gate entry while preparing. Maximum observed wall-frame intervals were 16.52 / 11.69 / 18.96 ms. This is a headless component measurement and does not establish rendered or transport acceptance.

The [five-player](evidence/asteroid-fields-enet-5.json) and [ten-player ENet reports](evidence/asteroid-fields-enet-10.json) passed initial/late joins, matching field arrangements and native colliders, regeneration, leave/re-entry, and teardown. The [final ten-player long-distance teleport run](evidence/asteroid-fields-enet-10-origin-final.json) also passes with the completed native movement fix, normal celestial areas, and native collisions enabled. All nine clients explicitly observed generation 2 before leaving and re-entering their fields; all ten processes completed clean teardown. Steam multi-account validation has not been performed; ENet results do not substitute for it.

The [five/ten-player rendered workload](evidence/asteroid-rendered-final/report.json) passed with one rendered host and four or nine headless ENet clients, each firing nine weapons while moving through separated asteroid regions. The large seed-1 universe contained 111 fields and 37,350 asteroids at maximum authored counts. Both 30-second samples began after preparation and warmup; screenshots and map interaction occurred afterward. All 15 processes completed and exited cleanly. A [supplemental ten-player run](evidence/asteroid-rendered-post-teleport/report.json) verifies the final source after the native teleport fix with identical configuration and ten clean teardowns. The final [map capture](evidence/asteroid-rendered-post-teleport/rendered-map-field.png) shows earned discovery with development mode and developer reveal both disabled.

| Players | Mean rendered FPS | Wall-frame p99 | Publication rate | Publication interval p99 | Active asteroids |
| --- | ---: | ---: | ---: | ---: | ---: |
| 5 | 60.00 | 17.61 ms | 30 Hz | 34.13 ms | 5,100 |
| 10 | 59.96 | 18.31 ms | 30 Hz | 34.53 ms | 9,450 |
| 10, final source | 59.95 | 18.27 ms | 30 Hz | 34.40 ms | 9,450 |

These are local observations, not a guarantee of zero dropped frames: maximum wall-frame intervals were 36.89 / 56.77 ms and cumulative GC pauses were 20.22 / 41.57 ms. The user's editor and editor-launched game remained open. The [initial rendered reports](evidence/asteroid-rendered-initial/report.json) preserve a failed ten-player frame target (about 48 FPS). The [collider-canvas control](evidence/asteroid-rendered-collider-control/report.json) isolated the improvement from hiding collider CanvasItems while keeping their physics enabled. A [shutdown failure](evidence/asteroid-rendered-shutdown-failure/report.json) was resolved in the test harness by awaiting session teardown and draining deferred finalization before engine exit; these operations are outside the timed sample.

The final-source supplement retained 30 resident fields, 9,450 active bodies, 10,950 pooled shells, and 175,200 shape nodes; host working set peaked at 1.55 GB. One 52.30 ms coordinator step occurred in the same sampling bucket as a 43.36 ms GC pause. Maximum wall-frame and publication intervals were 68.19 ms and 84.11 ms. Raw samples and source hashes are retained; this short local run does not establish long-duration or Steam performance.

The [final repository suite](evidence/asteroid-fields-final-tests.json) passed all three groups (70 + 56 + 1,226 checks), including wrappers for 969 headless Godot cases and the graphical station check. The [three-peer mining loop](evidence/asteroid-fields-mining-loop.json) passed exact 65-ore conservation, initial/late-join state, beam events, pickup ownership, whole-field regeneration, and stale-generation rejection. Per-field admission now includes an installed acknowledgement, bounded mining catch-up, and a synchronization barrier before movement/scanner readiness.

A separate mass long-distance teleport stall was traced to native kinematic movement history. [Stack capture](evidence/asteroid-fields-origin-stack.json) excluded the instrumented managed callbacks, and [disabling celestial areas](evidence/asteroid-fields-origin-celestial-control.json) did not remove the failure. The [standalone reproducer](evidence/asteroid-native-teleport/report.json) then reproduced stalls exceeding 45 seconds with ten bare ships and 6,000 active bodies / 96,000 convex shapes, without networking, world logic, stations, or celestial areas. Both origin and far destinations failed; bare ships and inactive shells did not. The exact [engine source](https://github.com/godotengine/godot/blob/ed1daf0bf/modules/godot_physics_2d/godot_body_2d.cpp#L533) expands swept bounds for kinematic movement regardless of CCD mode. Resetting native transform history removed the stall. The first Static-to-Kinematic control retained destination collision but emitted extra area exit/re-entry events. The final Rigid-to-Kinematic reset preserves broadphase classification; its 600,000-coordinate active-body control peaked at 16.82 ms per wall frame, and all 22 focused movement, teleport, and celestial-area checks passed. This reset now covers teleports, respawn/reuse, docking relocation, and client baseline/reconciliation boundaries. Ordinary continuous movement is unchanged. Eight new engine regression cases cover these boundaries, and the complete suite passes with the final reset. The final ten-player long-distance teleport acceptance and supplemental rendered check both pass. The component control is not a multiplayer performance claim.

The final obsolete-path audit also updated the older universe process fixture and README. The [three-peer universe regression](evidence/asteroid-fields-universe-regression.json) passed generated field counts and spawn clearance, live agent spawning, uninterrupted chunk crossing, late join, map roster, and teardown. All peers matched the large world's 328 celestial bodies, 83 field descriptors, and 19,961 described asteroids. Its isolated build had zero warnings and errors.

## Outcome and scope

Replace the development asteroid population with universe-wide, chunk-integrated mining fields. Fields have dense cores and sparse, winding arms. Players can navigate the arms, while cores may require mining a passage. Mining, collision, discovery, late join, unloading, and whole-field regeneration must work together in host-authoritative multiplayer.

The current population, placement, individual respawn, and global asteroid synchronization design is obsolete. Remove it directly; do not retain a development-fixture fallback, old wire format, compatibility aliases, migration, or parallel production path. Useful asset preparation, geometry, mining yield, loot transaction, and UI primitives can be retained after adapting them to the new ownership model.

The requested developer flag is implemented through `config.cfg` / `GameConfig`. Gameplay generation controls are authored under `assets/game_data/worlds/asteroids/`.

## Agreed gameplay

| Concern | Rule |
| --- | --- |
| In-system abundance | Start with 3–6 fields per system. |
| In-system population | Sample 150–300 asteroids per field. |
| Open-space abundance | Approximately one field per two systems, scaling with universe size. |
| Open-space population | Sample 250–750 asteroids per field; larger physical extent than typical system fields. |
| Shape | Dense cores with thin, winding arms and sparse outer regions. |
| Navigation | Arms are open; cores may obstruct ships enough to require mining passages. Obstruction does not require overlapping asteroid geometry. |
| Regeneration trigger | The first asteroid fully mined in a fresh field starts the timer. This includes plain asteroids. Partial mining does not start it. |
| Initial regeneration delay | 10 minutes. Later mining does not restart or extend the deadline. |
| Replacement | At expiry, replace the whole field once its area is clear of ships. Remaining asteroids are replaced too. Dropped loot retains its existing independent lifetime. |
| Replacement layout | A different arrangement within the same field area, selected from reusable arrangements. |
| Streaming | Active and inactive fields participate in the chunk system. Unloading preserves mining progress and the regeneration deadline. |
| Resource composition | Temporarily choose existing asteroid gameplay types with equal probability, including plain rocks. Keep composition separate for future customization. |
| Discovery | Approaching a field reveals it on the star map, and discovery survives unloading and regeneration. |
| Developer reveal | `use_dev_ateroid_reveal=true` shows all fields on the star map when `development=true`. Preserve this requested key spelling; do not introduce an alias. |
| Performance | Recycle arrangements, bodies, colliders, and buffers. Many distant fields must not produce recurring per-asteroid simulation or replication work. Target stable 60 FPS and 30 Hz networking for 5 players, with 10 supported. |

Weighting, specialized field types, fine-grained resource balancing, moving asteroids, party/guild implementation, disk persistence, and legacy behavior are out of scope. The two environment classes are placement/population rules, not a new field-archetype customization framework.

## Engineering defaults

These are recommended implementation choices, rather than additional user-selected gameplay requirements:

- Use `ceil(systemCount / 2)` for the initial open-space field count; make the ratio authored data.
- Begin with four immutable arrangements per field. Make the number configurable, require at least two, and avoid immediate repetition. Measure loading time and memory before increasing it.
- Keep a field's identity, anchor, envelope, environment classification, and sampled asteroid count fixed throughout the running world. Regeneration changes its generation number and arrangement, not its location or discovery identity.
- Store discoveries per player account for now. Add a clear query/publishing boundary so later party/guild sharing can merge account discoveries without moving ownership to a global reveal flag. Do not implement speculative parties, guilds, or permissions in this slice.
- The host generates authoritative placements. Clients receive the chosen arrangement and current mining state; they do not have to reproduce floating-point noise and packing exactly.
- Generate the arrangement bank during world loading. Runtime regeneration reuses it instead of running the packing algorithm during gameplay.
- If a valid configuration cannot fit its requested fields or exceedance would break configured resource budgets, fail loading with an actionable diagnostic. Do not silently drop fields, lower asteroid counts, overlap reserved areas, or fall back to the old generator.

No additional gameplay decision is required to start implementation. Profile-dependent pool sizes and placement appearance are validation work below; if the measured limits force a gameplay compromise, bring that concrete tradeoff back to the user.

## Configuration and authored data

Avoid hardcoded tuning. Follow the existing `config.cfg` / `GameConfig` path for runtime settings and a strict YAML definition plus schema for gameplay generation data. Reject invalid or missing required data; update bundled content and all callers directly.

### Runtime settings

Add the requested flag under `[general]` in `sMPGWM.Game/config/config.cfg`, default `false`, and expose it through `GameConfig.UseDevAsteroidReveal`. Its use requires `GameConfig.Development`. Reveal is a display override, not a mutation of earned discovery.

Add an `[asteroids]` section and typed, validated `GameConfig` values for:

| Setting | Initial value or selection rule |
| --- | --- |
| `regeneration_delay_seconds` | `600`; host-owned session setting. |
| `layout_variant_count` | `4`; host-owned session setting, minimum 2. |
| `preparation_budget_ms` | Start at `1.0` per frame for incremental native preparation; validate against the performance matrix. |
| `pool_retention_seconds` | Start at `3.0` to avoid boundary churn. |
| Native-body/shape and layout-memory limits | Set explicit defaults from the pool-sizing benchmark in phase 1; keep them configurable and validated. Do not guess a new universal asteroid cap. |
| Field transfer/admission work budget | Configure bounded preparation/transfer work; protocol row/byte safety limits remain explicitly defined in the protocol. |

Convert the regeneration duration to a host simulation-tick deadline using the existing simulation timing, not the 30 Hz send cadence or wall-clock time. Host generation settings are frozen for the session and included in session compatibility/metadata as appropriate. Clients use the host's deadline and field state rather than their own configuration. Local preparation budgets do not change authoritative outcomes.

### Gameplay data

Create `sMPGWM.Game/assets/game_data/worlds/asteroids/asteroid_fields.yml` and its schema, replacing the obsolete singular development field-preset data. Include it in normal definition loading and compatibility checks.

The new data owns:

- In-system field-count range, open-space field-count ratio, and the two asteroid-count ranges.
- Field-envelope sizing/coverage controls, separation between fields, world-border margins, celestial exclusion margins, station/hub approach clearance, and reserved spawn clearance.
- Domain-warp frequency/amplitude, main noise frequency/octaves, optional ridged mode, power exponent (start at `2.5`), and envelope/core/arm controls.
- Bounded candidate/retry limits and geometric spacing/penetration limits. No unbounded rejection loops.
- Approach-discovery distance measured from the field envelope, not its center.
- Eligible asteroid types and visual families. Selection is uniformly by gameplay type in this slice; weights are not added.

Use the existing PascalCase YAML convention and strict schema checks. Retain/adapt `asteroid_types.yml` for resource and hardness ranges and the appearance/family asset catalogue for visuals. A future composition policy must not require changes to placement, mining, or streaming.

Ordinary code constants are appropriate for positional wire indices, mathematical constants, and documented safety ceilings. Designer-tunable quantities belong in the settings/data above. Commit the calibrated starting values with the implementation, not as unnamed constants in the placement loop.

## Separate placement from the rest of the feature

Use three explicit responsibilities, without a general plugin framework:

1. **Universe field distribution:** selects field counts, anchors, environment classification, and reserved envelopes.
2. **Asteroid composition:** selects gameplay type, compatible appearance, rotation, and seeded initial mining properties.
3. **Within-field placement:** places planned footprints inside a local envelope according to a density strategy.

Introduce one small replaceable placement interface, such as `IAsteroidFieldPlacement`, selected at the composition root. Its input is immutable local geometry, the planned instances, seed, envelope, settings, and exclusions. Its output is positions/orientations plus diagnostic failure information. It must not know about `GameWorld`, scene nodes, multiplayer peers, mining state, or map UI. Geometry/noise helpers can be implementation details behind that interface.

Changing from warped noise to another placement strategy should change the strategy and its authored settings/tests, not the runtime lifecycle or network protocol. Identify the generator/settings in the content fingerprint for reproducibility; do not preserve old implementations for compatibility.

### Field distribution

Choose anchors with seeded spatial rejection/separation, using an index of reserved volumes. In-system envelopes must fit completely inside the circle defined by `UniverseSystemDefinition.Position` and `Radius`, not merely its axis-aligned bounding box. Open-space envelopes must not intersect any of these system circles and must fit inside the universe's playable bounds. Prevent overlapping field envelopes initially; avoid special cases for merged fields.

Treat classification and collision exclusions separately. Celestial physical footprints use `CelestialFootprint` and the manifest's parallax factor, not raw artwork radii. Reserve stars, planets, moons, station collision volumes and hub approaches, and player/agent spawn volumes before accepting a field envelope. Establish station placement and these reservations before scattering fields; remove the old dependency on spawn-fixture asteroids when determining station positions.

All arrangements must fit the same reserved envelope, including full rotated collider footprints. Size envelopes from planned geometry and authored coverage controls so asteroid counts do not accidentally produce equally sized system/open-space fields. Tune footprint size and arm/core contrast with representative visual captures; this is foundational placement verification, not specialized field balancing.

The existing legal parallax range includes settings that can make celestial gameplay footprints consume most free space. Validate combinations explicitly. Support bundled small/medium/large worlds at the shipped settings; test extreme incompatible settings for clean failure with seed, system, exclusion reason, and requested counts. Do not silently reduce the agreed ranges.

### Density and packing

Operate in field-local coordinates, preferably double precision for placement/clearance calculations. A proposed initial density implementation is:

```text
p = normalized field-local position
q = p + warpAmplitude * (noiseA(p * warpFrequency), noiseB(p * warpFrequency))
n = mainNoise(q * mainFrequency)
b = clamp((n + 1) / 2, 0, 1)
if ridged: b = clamp(1 - abs(n), 0, 1)
D(p) = pow(clamp(envelopeAndCoreMask(p, q) * b, 0, 1), exponent)
```

Use independent seeded warp channels. Start without ridged sharpness; retain it as an authored option. A simple `1 - abs(noise)` ridge transform and a true multi-octave ridged fractal are different implementations, so name/configure the selected one accurately.

Warped noise alone does not guarantee a center or recognizable arms. The bounded envelope/core mask must deliberately provide those features; warp its structure as needed. Normalize and clamp before applying the power curve. Godot's FastNoiseLite supplies seeded noise/domain-warp and ridged controls, but its output is not universally restricted to `[-1, 1]`. [Godot FastNoiseLite](https://docs.godotengine.org/en/stable/classes/class_fastnoiselite.html)

Use density to bias candidate acceptance, then enforce geometry separately. A density value does not guarantee non-overlap, a navigable arm, or the requested count. Use a spatial broad phase and local narrow-phase checks. Sample exactly the requested count within its range; if deterministic bounded attempts cannot place it, report failure rather than silently truncating it. Any retry/envelope-sizing schedule must depend on seed and attempt index, never elapsed frame time.

Arms should admit a reference ship through their intended open routes. Dense cores may lack ship-width paths, but asteroid colliders themselves must remain valid and within the authored contact allowance. Include geometry-based clearance checks and visual inspection of multiple seeds.

## Two distinct kinds of reuse

### Arrangement bank

Build four compact, immutable local layouts per field initially. Store numeric placement/appearance arrays, not nodes, duplicated textures, or per-instance transformed polygon copies for every variant. Variant geometry and appearance must agree: changing appearance later can invalidate packing, so composition participates in each bank entry's construction.

Use independent stable seed streams for field distribution, composition, placement, variant ordering, and mining properties. Use a deterministic shuffled cycle of bank entries, avoiding the last entry across cycle boundaries. A finite bank will eventually repeat; that is intentional reuse. Every replacement still increments the field generation.

Initial hardness and resource amounts can be generated from `(world seed, field ID, generation, asteroid slot, purpose)` into reusable state buffers. Do not use `Random.Shared`, enumeration order, pooled node identity, or loading order. Reproduce a problematic field from its seed, settings/content identity, field ID, variant, and generation.

Build banks with loading progress, cancellation, validation, and a memory limit. Four variants multiply placement work, so benchmark startup as well as gameplay. An inactive field can change its selected bank entry and reset its lightweight state without constructing any Godot objects.

### Physical objects and buffers

Use reusable asteroid body shells that bind shared prepared textures and convex shapes at safe boundaries. The current catalogue has many appearances; do not reserve each appearance's independent worst-case node population. Prefer shared shells or collider-capacity buckets so an inactive appearance does not strand a large dedicated pool.

Prewarm compatible shape-node capacity; reset bindings, generation/slot identity, collision layers, disabled shapes, visibility, tooltips/selection references, and event subscriptions on return. Retain the inactive body's transform and overwrite the complete transform on its next binding; moving unused bodies to the origin adds unnecessary native work. Never mutate a shared shape resource to represent one instance. Return buffers and shells for reuse; dispose them when the world ends.

Pool size follows measured concurrent spatial demand and a configured memory budget, not the total universe population. Include all bank variants when computing shape/appearance demand. Reserve during loading, prepare additional capacity ahead of travel with a bounded per-frame budget, and retain free capacity briefly to avoid churn. Routine warmed traversal and repeated regeneration must reuse capacity without recurring allocation growth.

Pooling removes creation/destruction churn, not the cost of active rendering and collision. Unity's official pooling guidance similarly emphasizes reuse and sizing for concurrent demand; apply that principle to Godot's resources and physics boundaries rather than importing Unity APIs. [Unity pooling guidance](https://learn.unity.com/tutorial/use-object-pooling-to-boost-performance-of-c-scripts-in-unity)

## Chunk residency and lifecycle

Reuse `UniverseChunkCoordinator` and the existing 16,384-unit chunk size, active demand, resident ring, and cache ring. Index each field into every chunk intersected by its complete envelope; a center-only lookup is incorrect for boundary-spanning fields.

Keep three concepts separate:

- Field simulation demand/active state.
- Native preparation/cache residency.
- Asteroid depletion within the current field generation.

Do not reuse the old mining `Active` boolean to mean field streaming activity. Inactive fields preserve identities, mining damage/yield progress, discovery ownership, selected layout, and timer state in plain data. They have no per-asteroid frame/tick callbacks.

Begin with whole-field activation: any intersecting demanded region makes the field relevant; a field is released only after all demands end and retention permits it. Use demand/reference counts and changed chunk sets, not full universe scans every tick. The host uses the union of player demand and necessary authoritative agent/interaction demand. Each client uses its own interest set. A host player moving away must not unload a field still needed by another player or an active agent.

Initial mapping: intersection with the resident ring requests native field activation and per-peer field admission; the outer cache ring requests advance preparation/retention only. The player's center chunk alone is not enough lead distance for collision readiness. Explicit agent/interaction demand may also activate a field. Reference the existing ring configuration, validate its lead distance against the performance tests, and avoid scattering independent radius constants across subsystems.

Whole-field granularity is acceptable only if the ten-separated-player benchmark passes. Keep field identity separate from physical residency so chunk-level subsets can be introduced if profiling proves necessary; do not implement two streaming schemes initially or quietly exceed the pool budget.

Prepare before a ship can reach the field. Resident/cache rings provide lead time, but account for maximum ship speed, collider radius, projectiles/tool reach, and measured preparation/transfer time. Spawn, teleport, and late join require explicit destination readiness. A field must never appear traversable to a predicting client when the host already treats it as an obstacle.

If preparation/admission misses its deadline, use an explicit bounded loading/resynchronization or movement-readiness guard. Never allow entry through absent colliders, hide the failure by omitting asteroids, or expose a partially installed generation. Normal flight must not encounter this guard in the acceptance scenarios; a frequent guard is a failed performance test, not successful streaming.

## Mining and whole-field regeneration

Preserve the current authoritative tool hit/impact calculation, yield rules, and transactional loot acceptance unless a change is required by the new identity model. Multiple players mining the same asteroid must still produce exactly one depletion and no duplicate resources.

Each field has a stable ID, current generation, selected layout index, revision, and either no regeneration deadline or one absolute host-tick deadline. On the first committed transition of any asteroid to fully mined, set the deadline once. A failed loot-storage transaction must not start the timer or partially consume the asteroid.

Schedule deadlines with an expiry queue or equivalent event-driven mechanism. Do not run a timer per asteroid or count depletion percentages. Inactive time counts normally. Expiry marks a replacement due; it does not immediately repopulate an occupied field.

Before replacement, check the envelope and safety margin against all relevant ship collision geometry, including agents and docked ships where applicable, and finish/cancel in-flight interactions consistently. A field that remains occupied may remain due indefinitely. Recheck due fields when occupancy changes or at a bounded low-frequency interval, not every asteroid on every tick.

Select the next cached arrangement, prepare/reset state, and replace the generation at a safe simulation/physics boundary. Stage replacement work under the preparation budget; keep the region unready if an active physical replacement spans frames. Inactive fields need only a data transition. Never enable old and new collider generations together or silently skip occupied replacement slots.

Replacement resets all asteroid mining state, starts a fresh generation with no timer, and invalidates old targeting/hit/selection bindings. It does not erase account discoveries or existing loot. Any late message for the previous generation is ignored/rejected without changing the new field.

## Host authority and replication

The host owns field distribution, chosen layouts, mining state, deadlines, and regeneration. Publish compact field descriptors separately from live asteroid state. Descriptor/map availability must not instantiate bodies or grant earned discovery.

Use numeric `(field ID, generation, asteroid slot)` references throughout body bindings, mining results, sensor selections, baselines, and deltas. Preserve the existing session identity and add a field subscription/admission epoch so delayed packets from an old visit cannot recreate an unloaded field of the same generation.

Transfer the host's current arrangement and mining baseline in bounded positional-array batches when a peer needs the field. Do not transfer every universe asteroid on every join or replicate every cached arrangement to clients. Clients need the current authoritative arrangement, not the host's entire bank.

Validate field identity, generation, content fingerprint, expected count, unique slot indices, appearance indices, finite local coordinates, envelope containment, mining invariants, row/chunk/byte limits, and complete receipt before commit. Use a reusable pure validator for both local generation and received state. Local installation must not impersonate a network session to get validation.

Stage complete field data, state buffers, and native resources before publishing them. Failure/cancellation discards staging and returns resources without leaving partially installed world dictionaries or active bodies. Revalidate admission generation/session after every asynchronous yield.

Capture a baseline at revision R, then deliver later revisions in order or restart the bounded admission if its retained delta backlog overflows. Do not lose mining changes that occur while a peer installs a field. Require readiness before allowing the peer's gameplay to depend on its colliders. Reject duplicate/stale baselines, old generations, and obsolete subscription epochs.

Track dirty asteroid slots/field metadata as mutations occur. Build outgoing changes from those dirty sets and reusable per-peer relevance lists; do not scan all world mining states each network tick. Field leave releases the peer's native representation and subscription while preserving host state. Re-entry and reconnect install a current baseline.

Regeneration also updates peers that remain subscribed outside the field's ship-clear envelope. Invalidate their pending and installed old-generation admissions and proactively send a new current-arrangement/mining baseline; do not wait for leave/re-entry. Release or suppress their old colliders at the coordinated replacement boundary, discard old-generation deltas, and gate entry until each affected peer acknowledges its replacement generation. A slow peer must not stop unrelated fields from simulating.

Remove asteroid responsibilities from the old global `WorldResourceReplication` path. Preserve station/trading and independent loot behavior. Mining and loot changes must represent one committed host transaction, with consistent publication order and no resource duplication when a field unloads or regenerates.

This follows the spatial relevance principle documented for Epic's Replication Graph: persistent lists can be reused across frames and connections instead of evaluating every object against every peer. The concrete field protocol here is a project design, not a claim that Fortnite uses this asteroid architecture. [Epic Replication Graph](https://dev.epicgames.com/documentation/unreal-engine/replication-graph-in-unreal-engine)

## Discovery and star map

Store earned field IDs in a world-owned discovery store keyed by the existing authenticated player account identity. Do not attach discovery to a ship, peer connection ID, or `CurrencyAccount` balance logic. Respawn/reconnect to the same running world retains it; ending the world discards it because persistence is out of scope.

A host-side proximity query against indexed field envelopes grants discovery. Use the authored approach distance; loading a chunk or receiving metadata alone is not discovery. Send each player their discovery baseline on join/reconnect and subsequent additions. Initially, only that account's discoveries are shown. Keep the query/publishing service distinct from the map so a later party/guild policy can expose the union of eligible accounts' discoveries without rewriting the store or field protocol.

Extend `UniverseMapPlot`/`UniverseMapView` with field-level markers or envelopes and the existing waypoint interaction. Do not create hundreds of map sprites per field or instantiate gameplay asteroids to draw the map. A stable field envelope remains meaningful while arrangements rotate. Refresh cached map drawing on discovery, metadata, or view changes rather than rebuilding every field every frame.

Developer reveal shows all field descriptors locally when both flags are enabled, without marking them permanently discovered. Turning it off restores normal visibility. Test world replacement, reconnect, and regeneration so old-world IDs cannot leak into the map.

## Carry forward review findings 1–5

| Finding | Required resolution |
| --- | --- |
| 1. Respawn collision precision | Share local-coordinate clearance logic for initial placement and regeneration/activation safety. Cache ship-local convex pieces and transform them for queries. Empty/invalid decomposition is a failure, never proof that space is clear. Test near maximum supported world coordinates. |
| 2. Inactive celestial cleanup | Fix the existing `GameWorld.Universe` / `AreaEffectSimulation.SetActive` path so unchanged inactive states do not repeatedly walk every tracked ship. Preserve explicit cleanup on transitions, ship removal, and teardown. Apply the same transition-driven rule to fields. |
| 3. Partial asteroid installation | Validate and stage all descriptor, mining, and native state before publication, with complete cancellation/failure cleanup. Include invalid resource references and pool failure in tests. |
| 4. Network-dependent local validation | Replace `ValidateAsteroidLayout`'s synthetic session/collector/chunks with a pure shared validator. Keep transport sequencing in admission only. |
| 5. Unseeded mining properties | Replace `Random.Shared` with independent reproducible streams using field/generation/slot identities. |

Findings 6–7 from the earlier review (authored station eligibility and generator responsibility extraction) are already addressed and are not part of this asteroid replacement.

## Implementation sequence

Each phase is part of one playable replacement, not a separate finished feature.

1. **Definitions and performance envelope.** Add configuration/YAML/schema, strict validation, and compatibility identity. Measure existing appearance/convex-shape requirements and a representative pooled-shell workload for ten separated players. Set explicit pool/memory defaults and bounds. Create a repeatable baseline benchmark before changing runtime behavior.
2. **Distribution and replaceable layout generation.** Establish static reservations, distribute fields from the universe seed, implement the density placement strategy and immutable arrangement bank, and generate during loading with progress/cancellation. Verify counts, seeds, clearances, and visible cores/arms across world sizes.
3. **World state, clearance, and residency.** Introduce field/generation/slot identity, data-owned mining state, chunk membership, shared collision checks, staged installation, reusable physical shells, and transition-driven activity. Include the celestial cleanup fix from finding 2.
4. **Mining and regeneration.** Integrate tool hits, scanner selection, yield/loot transactions, the first-depletion deadline, clear-field replacement, variant reuse, and stale-generation rejection. Exercise repeated unload/reload and occupied expiry.
5. **Per-peer synchronization.** Replace the global asteroid baseline and mining publication with field admission, current-state baselines, dirty deltas, readiness, leave/re-entry, and join/reconnect handling. Test while other players keep mining.
6. **Discovery and map.** Add account-owned discovery, replication of additions/baselines, field map rendering, and developer reveal through `GameConfig`.
7. **Remove obsolete paths and validate the complete loop.** Remove individual respawn, development asteroid spawners/placement presets, world-sized asteroid pools, old 256-limit assumptions and codecs, and obsolete tests. Run correctness, transport, graphical, and performance acceptance before claiming completion.

## Repository touchpoints

| Area | Inspect/update |
| --- | --- |
| Startup | `GameFlowSystem/GameFlowManager.cs`, `WorldSystem/WorldPopulation.cs`, `WorldSystem/UniversePopulation.cs`, `AsteroidSystem/DevelopmentResourceFixture.cs`; eliminate fixture dependence for production fields while retaining unrelated development resources where still used. |
| Definitions/assets | `AsteroidCatalogue*`, `AsteroidFieldDefinition*`, `AsteroidFieldFamily`, type/family YAML and schemas, appearance preparation/cache/export code. Keep the prepared shared-asset pipeline where useful. |
| Placement | Replace `AsteroidFieldGenerator`, `AsteroidFieldRequest`, `AsteroidFieldRecord`, and `AsteroidFieldLayout` responsibilities with the new distribution/layout contracts; exact type names may follow repository conventions. |
| Runtime | `GameWorld.Asteroids.cs`, `GameWorld.Mining.cs`, `AsteroidPool`, `AsteroidBody`, mining snapshots/state, restored-state code, tool-hit and sensor selection consumers. |
| Chunks/celestials | `UniverseChunkCoordinator`, `UniverseStreamingConfig`, `GameWorld.Universe.cs`, `AreaEffectSimulation`. |
| Networking | `NetworkManager.Asteroids.cs`, asteroid baseline protocol/codec/collector, `WorldResourceReplication`, `WorldResourceCodec`, `NetworkManager.WorldResources.cs`, mining hit events/codecs, readiness and teardown. |
| Discovery/UI | Existing account/session binding, `UniverseMapPlot`, `UniverseMapView`, `UniverseMapProjection`, `GameConfig`, bundled `config.cfg`. |
| Tests/tools | Generator, pool, mining, collision, baseline/codec, resource replication, network-process and map tests; transport/benchmark harnesses. Replace obsolete expectations rather than preserve old formats. |

Do not blindly delete a file named above: remove obsolete responsibilities and all callers, preserving unrelated station, loot, or asset behavior. Do not create persistence/migration work to preserve development data.

## Acceptance and evidence

### Correctness

- Deterministic field distribution, variant banks, composition, and mining properties for identical inputs; independent streams remain stable when preparation order changes.
- Correct field/count ranges, envelope containment, system/open-space classification, full rotated-footprint clearance, station approaches, and spawn exclusions. Clean failure for impossible placement.
- Replace placement with a test strategy without changing mining, chunk, or network code. No placement work invoked on normal gameplay regeneration.
- Fields crossing chunk boundaries remain active until all demands end. Ten distant players and agents do not unload each other's obstacles.
- First partial damage does not arm regeneration; the first fully mined asteroid arms it exactly once; later mining does not postpone it; inactive time counts.
- Expiry while occupied stays pending. Clear-field replacement changes generation/layout, replenishes remaining and mined slots together, preserves loot/discovery, and rejects stale hits/selection/messages.
- Reused bodies retain no old IDs, collision shapes, visibility, or subscriptions. Invalid geometry and partial baseline/native preparation fail safely without partial installation.
- Mining contention and loot-storage failures preserve transaction semantics. Late join, field entry/exit/re-entry, disconnect/reconnect, cancellation, malformed batches, and updates during baseline transfer converge correctly.
- Approach discovery survives ship death, reconnect, field unloading and regeneration; it is account-owned. Developer reveal is gated and does not contaminate earned discovery.

### Performance

Measure, rather than claim, “no performance impact.” Report hardware/build, seed/settings, total fields/asteroids, active bodies/shapes, pool memory/high-water marks, frame/tick time distributions, allocations/GC, network bytes, and field-admission latency.

The required targets are 60 FPS and stable 30 Hz networking. Start with the configured 1 ms/frame preparation budget. Phase 1 establishes explicit subsystem and memory budgets on the target machine before final pool sizing; the implementation is not complete while those limits remain unspecified or unmeasured.

Acceptance scenarios include:

- Five players mining together, then ten players in disjoint maximum-size field regions, with normal ship/weapon/loot workloads.
- Many additional inactive fields while holding active demand fixed: no recurring per-asteroid inactive scans, native-body growth, or mining replication growth.
- Warmed travel repeatedly crossing boundaries at maximum supported speed, rapid direction reversal, and entering/exiting fields across overlapping player demand.
- Simultaneous due regeneration across multiple fields, including occupied deferral, inactive regeneration, and reuse over many cycles. Pool/object counts must plateau rather than grow with cycles.
- Late join/teleport into a populated field while others mine; throttled transfer and frame-budgeted installation must not stall unrelated simulation.
- Worst supported field distribution and all cached variants for native shape requirements. Neither the old 256 total cap nor a count-only unit test is performance evidence.

No continuous managed allocations in idle field scheduling/residency/dirty-state bookkeeping after warm-up. Measure inevitable transport encoding allocations separately and keep them bounded by actual changed/relevant state. Confirm no recurring node creation/destruction or collider rebuild during warmed field reuse. Screen/map rendering and Godot native physics must be profiled, not inferred from pure C# timings.

### Validation commands and deliverables

Run the repository test runner (`python tools/run_tests.py`) and relevant focused Godot fixtures while developing. Extend the existing asteroid/universe separate-process transport harness for five- and ten-player field streaming, late join, mining, and generation replacement. Record ENet and Steam evidence separately; an ENet pass is not Steam acceptance.

Keep representative field screenshots/density previews, benchmark output, and transport reports with their seed/settings. Mark any new production-located test helpers with unique `TEST-SUPPORT` markers and consuming tests, following `AGENTS.md`. Finish with an obsolete-path audit and a concise report of measured limits and remaining failures.

## New-context starting instruction

Implement this plan as a replacement for the existing asteroid population. Begin by reading `AGENTS.md`, this document, current tests, and current repository state. Preserve the already completed station eligibility, universe extraction, and trader search-focus fixes. Make runtime settings configurable through `config.cfg`/`GameConfig` and gameplay generation data through YAML. Do not introduce legacy behavior or migrations. Complete the playable mining/streaming/regeneration/discovery loop and its multiplayer/performance evidence; do not stop after only producing new layouts.
