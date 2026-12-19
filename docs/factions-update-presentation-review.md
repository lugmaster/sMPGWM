# Presentation review for factions_update

Local `main` at `2771933c` is the merge base of `factions_update` at `e0b27580`. The 13 commits changed 462 files in `sMPGWM.Game`, including 201 C# files, with 7,074 insertions and 2,038 deletions. The counts exclude the cleanup in `5a8a84e9` and the follow-up fixes below.

**Clients see the gameplay result. They can miss individual combat cues.** The host sends state, timing and contact geometry. Each peer renders its own materials, particles, HUD and audio. The latest direct ship shield contact now survives loss of its shot. Earlier contacts in the same 30 Hz update and transient tracers, tool beams and sounds still depend on timely delivery.

## What reaches a client

| Feature | Source and client behavior | Limits |
| --- | --- | --- |
| Engines and thrusters | [Movement samples](../sMPGWM.Game/Scripts/MovementSystem/MovementWire.cs) carry flight state, cruise hysteresis, input and pose. [Remote interpolation](../sMPGWM.Game/Scripts/MovementSystem/RemoteMovementPresentation.cs) drives jet selection, throttle, particles and engine loops for ships and NPCs. | Remote motion is buffered. The local ship uses prediction. A short maneuver between samples can be missed. |
| Damage, cloak and Shield Block | [Reliable gameplay updates](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.GameplayDeltas.cs) convey shield state, hit revision and active effects. [Ship presentation](../sMPGWM.Game/Scripts/ShipSystem/ShipPresentation.cs) derives tint, hit animation and observer-specific visibility. | Several hits can produce one revision change on screen. Joining or recovering restores state and suppresses historical one-shots. Online shields get an activation sweep when the session becomes ready. |
| Buffs and targeting | [ActiveEffectList](../sMPGWM.Game/Scripts/UiSystem/HudSystem/ActiveEffectList.cs) uses the local player's replicated effects, deadlines and estimated host tick. [Scanner](../sMPGWM.Game/Scripts/UiSystem/HudSystem/ScannerControl.cs) and [brackets](../sMPGWM.Game/Scripts/UiSystem/HudSystem/TargetBracketControl.cs) use shared definitions and observer relationships. | Hover, selected target, sensor visibility and countdown rounding can differ by player. The client sees its own HUD. |
| Hitscan and tool beams | [Shots](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Weapons.cs) and [pulses](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Tools.cs) use the unreliable real-time channel. The [weapon binding](../sMPGWM.Game/Scripts/VfxSystem/WeaponPresentationBinding.cs) applies shield hits at the target's local contact point. | The reliable update carries a contact revision and local point. Clients schedule recovery on the remote timeline, coalesce duplicates and retain up to four pending ripples per ship. New players skip historical contacts. |
| Projectiles, areas and destruction | [Projectile events and baselines](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Projectiles.cs) and [areas](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Areas.cs) use reliable delivery. Live ship death triggers the configured explosion and sound. | Joining restores active flights and areas. Historical explosions and launch audio are skipped. A late projectile impact can still animate after its sound has expired. |

## Caching, pooling and warmup

[Definition startup](../sMPGWM.Game/Scripts/GameplayDataSystem/DefinitionStartup.cs) prepares ship, station and presentation assets. [Session creation](../sMPGWM.Game/Scripts/GamePlaySystem/GameSessionFactory.cs) installs the controllers. The systems share preparation and reuse code, with different lifetimes for transient effects, ship attachments and music.

| System | Shared implementation | Allocation and reuse |
| --- | --- | --- |
| Shaders | [VfxAssetProvider](../sMPGWM.Game/Scripts/VfxSystem/VfxAssetProvider.cs) caches resources by path and validates canvas shaders for weapon and tool profiles. Ship and thruster scenes supply their own materials. | Shared materials use instance parameters for independent hit, hover, shield, thrust and beam state. Each shield has four ripple slots. One material now serves all 192 beams of a tool profile. |
| Effects | [VfxEffectPool](../sMPGWM.Game/Scripts/VfxSystem/VfxEffectPool.cs) manages preallocated slots and active and free indices. [Weapons](../sMPGWM.Game/Scripts/VfxSystem/ShotPresentationController.cs), [tools](../sMPGWM.Game/Scripts/VfxSystem/ToolPresentationController.cs) and [explosions](../sMPGWM.Game/Scripts/VfxSystem/ExplosionPresentationController.cs) share it. | Bundled content reserves **3,168 slots** per session. Six weapon profiles use 2,464, shield arcs use 320, beams use 192 and three explosions use 64 each. Shield arcs are separate from shader ripples. |
| Sound | The provider caches streams by path and sound groups by definition. [PositionalSoundPool](../sMPGWM.Game/Scripts/VfxSystem/PositionalSoundPool.cs) supplies 24 voices per pool for fire, impact, explosion and ship systems. A tool pool is created when a pulse has audio. | [Shield recharge](../sMPGWM.Game/Scripts/VfxSystem/ShipSoundPresentation.cs) has another 24 loop voices. [Engines](../sMPGWM.Game/Scripts/VfxSystem/EngineFeedback.cs) keep one or four voices per ship. [Music](../sMPGWM.Game/Scripts/AudioSystem/MusicLibrary.cs) loads playlists separately. Pitch variation and combat music are local. |

[Graphics warmup](../sMPGWM.Game/Scripts/VfxSystem/PresentationWarmup.cs) draws a small offscreen viewport while the camera settles. It samples ship materials, exhaust, particles, arcs, weapon sprites, explosions and beam materials. It leaves sound playback and the live pools alone. HUD slots are allocated on first use and then reused. Individual mods can still incur first-use costs for resources outside these samples.

## Fixes applied during review

- **Death before removal.** A station fighter killed on an odd physics step could leave the topology before the next gameplay delta. The regression failed for an odd-step death and passed for an even-step death before the fix. [GameplaySimulation](../sMPGWM.Game/Scripts/GamePlaySystem/GameplaySimulation.cs) now steps the station pools on the first physics step after publication. Both [death cases](../sMPGWM.Tests/WorldSystem/WorldPopulationTests.cs) pass. Station spawn timers now advance in 30 Hz increments, which can shift the exact spawn frame.
- **Shots in flight.** A host-confirmed hitscan shot now uses its world-space geometry when its shooter disappears before presentation. A live shooter still checks the corresponding ship and weapon state. The [two-process test](../sMPGWM.Tests/NetworkSystem/PresentationTransportScenario.cs) removes the shooter immediately after staging a hit.
- **Reuse and audio.** Recycled and respawned ships clear the hit revision and flash. [ShipFactory](../sMPGWM.Game/Scripts/ShipSystem/ShipFactory.cs) builds engine nodes during assembly and inactive ships stop their engines. Voices prefer idle slots before interrupting eligible sounds. The six-tick sound age limit now applies to projectile impacts using their event time.
- **Less repeated work.** Removed a duplicate remote interpolation path and a second buffer traversal. Turret textures are prepared once. Tool shaders now declare `instance uniform float phase` so [independent pulses](../sMPGWM.Tests/ToolPresentationTests.cs) share a material. Fixed the case of the fighter texture path and checked all 91 matching asset references in bundled entity data against tracked paths.
- **Network contract.** [Loot rows](../sMPGWM.Game/Scripts/NetworkSystem/WorldResourceCodec.cs) use validated numeric catalogue indices and reject invalid types, quantities and old rows. The [handshake](../sMPGWM.Game/Scripts/NetworkSystem/Compatibility.cs) now requires protocol 34 for shield contact revisions and turret identifiers. World resources use format 5. All peers need the updated build and matching game data. Local shield outline padding no longer affects compatibility.

The timing race and string loot reference were inherited from `main`. Both affected code exercised by this branch.

## Follow-up fixes by review priority

| Priority | Change | Evidence |
| --- | --- | --- |
| Low | [Weapon](../sMPGWM.Game/Scripts/VfxSystem/WeaponPresentationBinding.cs) and [tool](../sMPGWM.Game/Scripts/VfxSystem/ToolPresentationBinding.cs) bindings use one pair of presentation clocks. Both controllers convert ticks with `SimulationTiming.DeltaSeconds`. | A beam and shield arc advance independently of the local clock and expire together at the remote deadline. |
| Low | [Weapon hits](../sMPGWM.Game/Scripts/VfxSystem/ExplosionPresentationBinding.cs) play only the selected shield or hull sound. A destruction event can still play that same explosion's own sound. | [Explosion tests](../sMPGWM.Tests/ExplosionPresentationTests.cs) use a sound-bearing animation for both contact types. |
| Medium | [Turret visuals](../sMPGWM.Game/Scripts/VfxSystem/TurretVisuals.cs) apply the accepted direction on the firing frame after local tracking. Existing fields identify the ship or station and mount. | [Tests](../sMPGWM.Tests/TurretSimulationTests.cs) offset each barrel before delivering a real shot. The two paths currently resolve the same range. Four-station timing did not justify adding a target cache. |
| Medium | [Positional sounds](../sMPGWM.Game/Scripts/VfxSystem/PositionalSoundPool.cs) cull beyond the audible radius and allow nearby cues to interrupt more distant bands. Counters separate refusals by bus, culls and early interruptions. | [Audio tests](../sMPGWM.Tests/CombatPresentationTests.cs) saturate the pool with a distant volley and verify that the nearer cue plays. |
| Medium | The [combat profile](../sMPGWM.Tests/CombatPresentationProfile.cs) measures first use and sustained combat through the project renderer. The graphics warmup runs during the existing camera wait. | The profile verifies pixels in the warmup viewport, voice contention and sustained effect reuse. |
| High | [Startup](../sMPGWM.Game/Scripts/VfxSystem/VfxAssetProvider.cs) rejects more than **8,192 pooled visual nodes** before any session pools are allocated. It counts only selected weapon roles, plus arcs, explosion sprites and all beam scene descendants. | The supplied content uses 3,360 nodes. [Boundary tests](../sMPGWM.Tests/VfxAssetProviderTests.cs) accept 8,192 and reject 8,193. The limit leaves room for mods and caps node count. Native texture sizes, audio and mod-specific data remain variable. |
| High | Reliable rows use `0` for no new contact or `[revision, localX, localY]` for the latest contact. Shot and projectile impact events carry the same revision. A bounded history prevents duplicate ripples. | The [ENet scenario](../sMPGWM.Tests/NetworkSystem/PresentationTransportScenario.cs) sends one live hit and deliberately discards the next shot during movement recovery. Both exact points appear once. [Delta tests](../sMPGWM.Tests/NetworkSystem/GameplayDeltaTests.cs) check malformed rows and buffer reuse. |

## Measured behavior

The [optional profile](../sMPGWM.Tests/README.md) runs 300 rendered frames with ten ship controllers, four pirate stations and a 30-shot volley every four steps. Two runs used a GeForce RTX 4060 Ti, Forward+ with D3D12, 1024 × 768 and dummy audio. The ranges below span both runs. Timings include process startup work on first use and frame pacing during sustained play.

| Measurement | Result |
| --- | --- |
| Pool initialization | 30.21–32.48 ms, 9.07 MiB Godot static memory increase, 2.06 MiB managed allocations |
| First engine start and loading draw | 1.40 ms and 80.30–83.21 ms |
| First volley submission and first combat frame | 8.23–9.03 ms and 17.31–18.02 ms |
| Subsequent frame intervals | 16.66–16.67 ms median, 17.18–18.18 ms at the 95th percentile |
| Turret tracking | 0.041–0.053 ms median, 0.071–0.075 ms at the 95th percentile |
| Host movement, gameplay and shot encoding at 30 Hz | 0.038–0.042 ms median, 0.103–0.115 ms at the 95th percentile |
| Peak muzzle, tracer, impact and arc counts | 30, 60, 120 and 90. No visual pool drops. |
| Audio pressure | Both pools reached 24 voices. Of 2,250 requests per pool, 1,779 fire cues and 1,785 impacts were refused. Nearby cues preempted 24 voices. |

The initial draw has a measurable cost even with cached resources. Moving it to loading keeps it out of the first volley. Frame times still exceeded 16.67 ms at the 95th percentile. The voice limits intentionally discard overlapping cues during this stress case. These measurements cover local rendering and host encoding, excluding live Steam transport, nine remote processes, physical audio latency and a full world simulation.

## Verification

The default suite passed **963 tests**. The embedded Godot groups accounted for 1,279 checks across gameplay, networking, UI and five rendered scenes. These counts overlap. All **six explicit two-process ENet scenarios** and the separate combat profile passed. The shield tests cover full damage blocking, contact order, cloaking, late joins, recovery, duplicate suppression and queue overflow.

The changed game scripts follow their folder namespaces and have tracked or newly generated Godot resource IDs. The changes introduce no LINQ operations, custom Godot signals or game-side test hooks. The presentation code uses C# callbacks and built-in Godot frame events.
