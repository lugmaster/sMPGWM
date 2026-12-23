# Review of factions_update against local main

The comparison covers `c8fbaea9..c63694d0`, 29 commits and 535 changed files. The cleanup below is in the working tree on top of that comparison. I treated the bundled 6.14 entities and 6.0 schema as the source of truth for Tier 1. No entity values, old data readers, save migrations or alternate protocol paths were added.

## Recommendations from low to high priority

| Priority | Finding and next step |
|---|---|
| Low | **Audio configuration.** UI and Ambient route directly to Master and currently have no gameplay senders. Decide whether future UI and ambient sounds should follow the Sound slider before adding senders. Check the unused boss track trim in [config.cfg](../sMPGWM.Game/config/config.cfg#L110) against the three bundled playlists. |
| Low | **Mining across host snapshots.** [ShipRuntime.CaptureState](../sMPGWM.Game/Scripts/ShipSystem/ShipRuntime.cs#L125) saves active mining and tool draw, but the ship's asteroid lock is missing. [ToolSimulation](../sMPGWM.Game/Scripts/ToolSystem/ToolSimulation.cs#L61) cancels mining on the first resumed step before payment or extraction. Prefer saving mining as inactive with only the remaining tool draw. Add a restore test while mining and repairing together. Automatic resumption would require saving and validating the target generation and ship pose. |
| Low | **Mining cursor.** [The overlay](../sMPGWM.Game/Scripts/AbilitySystem/AbilityTargetOverlay.cs#L45) shows the blue crosshair whenever stationary, including over empty space or a distant asteroid. [Click handling](../sMPGWM.Game/Scripts/AbilitySystem/AbilityTargetingController.cs#L289) checks the selected asteroid and reach from the tool mount. If blue should mean a valid target, share the predicate and reuse the hover pick. Keep the host check. |
| Medium | **Tool event ownership.** [ReceiveToolPulses](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Tools.cs#L87) and [Enqueue](../sMPGWM.Game/Scripts/VfxSystem/ToolPresentationController.cs#L65) both filter remote pulse age and remember sequence numbers on different clocks. Give transport responsibility for sender, session and format validation. Use one acceptance step shared by local and remote presentation. Preserve delayed start, expiry, replay and reset tests. The two `ShotSequenceWindow` implementations also share a bitmap algorithm but differ in cutoff and capacity policy. Extract only that algorithm. |
| Medium | **HUD work while firing.** [ShipEnergyUsage](../sMPGWM.Game/Scripts/UiSystem/Items/ShipEnergyUsage.cs#L11) resolves full weapon values for each firing weapon. [Paired lookup](../sMPGWM.Game/Scripts/ShipSystem/ShipRuntime.Weapons.cs#L113) resolves the partner as well. Reuse effective rates by equipment revision, stat revision and trigger mask. Keep current tick, reload and eligibility checks live. Measure with both the HUD and inventory open before adding a cache. |
| Medium | **Burst and catch-up costs.** [Ore release](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.WorldResources.cs#L29) sends a reliable cue per release to each eligible peer. Count packets during simultaneous mining before batching cosmetic cues. [Station resource catch-up](../sMPGWM.Game/Scripts/SpaceStationSystem/SpaceStationRuntime.cs#L63) can also advance one tick at a time under a power deficit. Exercise a long inactive interval with low production before optimizing this path. |
| High | **Budget tracer memory before baking.** [VfxAssetProvider](../sMPGWM.Game/Scripts/VfxSystem/VfxAssetProvider.cs#L175) budgets pool nodes and caches unique glow sheets. [PreparedTracerGlow](../sMPGWM.Game/Scripts/VfxSystem/PreparedTracerGlow.cs#L15) checks individual image dimensions and array length. The sum of padded bytes is unbounded by those checks. Count unique padded RGBA8 bytes with 64-bit arithmetic before reading textures. Reject an oversized catalogue with a profile-specific error and test both distinct and repeated cache keys. Agree on a target memory budget first. |
| High | **Dependency warning.** The local build reported `NU1903` for `YamlDotNet 18.1.0` in [the game project](../sMPGWM.Game/sMPGWM.csproj). Review the package separately and run the catalogue, import and export suites after an upgrade. No dependency versions changed here. |

### Why the tracer budget matters

A 4096 × 4096 atlas can contain 64 distinct 512 × 512 regions. On a 32 × 32 grid, each 16 × 16 cell with energy glow becomes 80 × 40 pixels after padding. One baked texture is 2560 × 1280 × 4 bytes, or 12.5 MiB. All 64 add up to **800 MiB** before source and staging memory. A profile with one muzzle, one tracer and one impact adds only three pool nodes. The bake processes the whole grid even with a single active frame. This is a calculated modding case. I did not allocate the example during testing.

## System responsibilities and changes applied

| Area | Review |
|---|---|
| Definitions, config, loadouts and designer | The loader owns parsing and cross-references. The shared [behaviour schema](../sMPGWM.Game/assets/game_data/schemas/behaviour_schema.yml#L109) now prevents both grant lists from assigning runtime-owned `dead`, `energyDepleted` or `enemyStandby`. Conditions can still be queried. The designer parity fixture now matches the C# calculation. |
| Ship, equipment, stats, energy and shields | The runtime owns continuous draw while docked. Both [the HUD](../sMPGWM.Game/Scripts/UiSystem/HudSystem/PlayerStatsPanel.cs#L115) and equipment overview use it. Estimated firing draw remains separate from accepted shot costs. The armor tooltip already invalidates only on a value change. |
| Input, player control, movement and prediction | [Zero-step client updates](../sMPGWM.Game/Scripts/NetworkSystem/SynchronizationCoordinator.cs#L225) now process local toggles and targeting without consuming a pending fire press. A regression test covers delivery on the next actual command. Prediction still owns step count. |
| AI, sensing, factions, abilities and combat | Enemy perception and aim history belong to the agent. Ability eligibility, target categories and damage resolution stay in gameplay. Fixtures now separate enemy costs, loadout availability, explicit selection and cooldowns. The fixed-range starter scenarios use Shield Recharge and scripted accuracy. |
| Weapons, turrets, projectiles and collision | Bindings and modifiers supply effective values. Simulation admits shots and resolves contacts. Tests distinguish turret stats from handheld weapons, paired cadence from uninterrupted supply, and actual fighter energy depletion from a controlled fire-rate test. |
| World, spawning, stations, asteroids and loot | Spawner definitions supply intervals and caps. The host checks mining range and owns ore and pickups. Tests use current station waves and an explicit multi-ship fixture for replication. Reliable resource state and transient presentation serve different purposes. |
| Networking and sessions | Reviewed positional arrays, scalar fields and numeric entity references in the changed codecs. The handshake dictionary is local. The wire order is fixed. Protocol 45 is the current path. Transport tests use the development preset and explicitly select Shield Block on the client and host. |
| Inventory, hotbar, scanner and UI | The hotbar supplies selected abilities. Equipment supplies available abilities. Both presets start with no selections. Tests now select their required ability and verify its equipment source. The browser test pairs Vulcans on the starter ship. |
| Audio, effects and shaders | Preparation owns shared assets. Controllers schedule events and pools own reusable nodes. One-shot stream validation, the shared noise include and beam refresh order are detailed below. |
| Build and authoring tools | Windows and Linux packaging share [startup UID resolution](../tools/linux/build/prepare_project.py) for the main scene and audio layout. Import and designer tests use the current schema. The packaging scripts were reviewed without publishing builds or replacing a local export. |

## Audio and visual effects

The [bus layout](../sMPGWM.Game/default_bus_layout.tres#L49) sends Engines, Weapons, Explosions, Impacts, Abilities and TargetHits through Sound to Master. Each has a ten-band EQ. Weapons, Impacts and TargetHits apply compression after EQ at −19 dB and 2:1. Music, UI and Ambient feed Master directly. Master limits to −1 dB. The README and config comment now match the Vulcan's two −5 dB trims. No mix values changed.

[ShotPresentationController](../sMPGWM.Game/Scripts/VfxSystem/ShotPresentationController.cs#L247) chooses one cue for a direct hit, including a projectile impact. A local target contact goes to TargetHits. Other contacts use Impacts or Explosions. [ExplosionPresentationController](../sMPGWM.Game/Scripts/VfxSystem/ExplosionPresentationController.cs#L47) suppresses the extra explosion sound for that visual. Destruction explosions retain their own sound.

[VfxAssetProvider](../sMPGWM.Game/Scripts/VfxSystem/VfxAssetProvider.cs#L128) checks each one-shot variant even when an owned loop already cached that sound group. This covers WAV, Ogg Vorbis, MP3 and playlist loop flags. Custom nested stream graphs were outside the check. The mining hum, drones and shield recharge retain their own playback lifetimes.

The shared [noise include](../sMPGWM.Game/assets/shaders/field_noise.gdshaderinc) replaces duplicate thruster and ripple noise. Ship shields and mining beams still share the ripple function. A pooled beam now gets its new stroke and phase before becoming visible or notifying observers. The tracer and projectile paths reuse a glow texture and material for matching texture, region, grid and style. The [tracer shader](../sMPGWM.Game/assets/shaders/tracer_glow.gdshader) samples the precomputed texture once per fragment. Kit and disruption particle emitters use prepared GPU resources. Drone swarms use a prewarmed MultiMesh.

### Combat profile

Two isolated runs on an RTX 4060 Ti with D3D12 and dummy audio each covered 300 frames, ten simulated ships and four stations. See the [test instructions](../sMPGWM.Tests/README.md#L63) for reproduction.

| Measurement | Result |
|---|---|
| Pool setup | 3,489 nodes in 89.34–93.58 ms, 10.22 MiB Godot static memory increase, 3.23 MiB managed allocations |
| First volley and first combat frame | 11.38–14.19 ms submission and 21.52–24.75 ms frame interval |
| Subsequent frame interval | 16.67 ms median on both runs. The p95 values were 16.90 ms and 18.78 ms. |
| Turret aim and host snapshot/event encoding | 0.072–0.073 ms and 0.121–0.124 ms p95 respectively |
| Peak muzzle, tracer, impact, shield and kit counts | 30, 60, 120, 90 and 10 |
| Audio saturation | Both 24-voice pools filled. All 225 local shot and 225 local impact cues started. The pools dropped 1,642 weapon and 1,214 impact requests, combined 10 and 294, and preempted 475 voices. |

The first combat frame and p95 exceeded the 16.67 ms target in both runs. Capture frame timing around the first volley and separate CPU submission, GPU work and presentation waits before changing shaders. Local cue priority held during the burst. Check remote audibility on real output before changing pool sizes. The profile measures one rendering process and excludes physical audio, network transport and isolated GPU timings. It cannot certify 30 Hz delivery across a full multiplayer session.

## Guidelines and verification

The 314 C# files changed between commits passed primary-type, filename and namespace checks. The gameplay diff scan found no added LINQ queries or custom Godot signal declarations. The observation queue is copied on state capture. The 32 test-support marker IDs are unique. The assembly access marker now follows the two-line convention. No new test-only gameplay hooks were needed.

The baseline had 41 failing .NET entries including grouped Godot tests, eight Node failures and one designer Python failure. Gameplay tests now distinguish bundled balance assertions from controlled mechanics fixtures. The version tests retain negative cases to verify rejection of obsolete data. The browser test uses an isolated database seeded from current entities.

| Check | Result |
|---|---|
| Default .NET run including headless and rendered Godot groups | 1,162 passed. The runner counts a Godot group as one entry. |
| Explicit .NET checks | All 14 passed, covering 11 local ENet scenarios, designer export, host drone rendering and the combat profile |
| Designer Node tests | 63 passed |
| Python tool suites | 216 passed, including 117 designer tests. The celestial exporter skipped its existing symlink test because Windows could not create the link. |
| Designer Chromium smoke test | Passed, including draft, export, restore, pairing and selection workflows |
| Gameplay data validator | 622 definitions in 61 documents passed reference and cycle checks |
| Git whitespace checks | Both the branch comparison and working diff passed |

No tests were disabled to obtain these results. The [test guide](../sMPGWM.Tests/README.md) lists the separate commands for default tests, transport, designer export and profiling.
