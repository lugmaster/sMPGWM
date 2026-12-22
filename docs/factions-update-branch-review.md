# Review of `factions_update` against local `main`

Local `main` at `2771933c` is the merge base of `factions_update` at `c5b1245d`. The branch contains 32 commits and changes 956 files, including 488 C# files. It adds weapon controls, station encounters, targeting and ability changes, combat effects, UI and audio work, designer support and balance changes.

The review focused on host authority, join and recovery behavior, restoration, modded data, and recurring work in the physics and network loops. The findings below distinguish the committed comparison from the subsequent working tree fixes. The balance changes still need playtesting.

## Follow-up changes from low to high priority

| Priority | Change | Regression coverage |
| --- | --- | --- |
| Low | [Purge presentation](../sMPGWM.Game/Scripts/AbilitySystem/AbilityRuntime.cs#L171) follows an accepted psionic removal effect. Renaming the ability preserves the visual, and changing the effect under the old name removes it. | [Renamed and repurposed abilities](../sMPGWM.Tests/PurgePresentationTests.cs) and the [presentation transport scenario](../sMPGWM.Tests/NetworkSystem/PresentationTransportScenario.cs) |
| Medium | The [teleport cursor and outline](../sMPGWM.Game/Scripts/AbilitySystem/AbilityTargetOverlay.cs#L34) share a [hull check](../sMPGWM.Game/Scripts/AbilitySystem/TeleportPlacement.cs). Moving the destination or rotating the ship refreshes it immediately. With a fixed pose it runs every two ticks. Click and host checks still run independently. | [Moving obstacles, cursor changes and rotated hulls](../sMPGWM.Tests/ShortRangeTeleportTests.cs) |
| Medium | [Weapon and impact audio](../sMPGWM.Game/Scripts/VfxSystem/PositionalSoundPool.cs) prioritizes local feedback for 15 ticks within each 24-voice pool. Identical distant remote cues at the same origin and presentation tick can share a voice. | [Full pools, priority and combining sounds](../sMPGWM.Tests/CombatPresentationTests.cs) and the rendered combat profile |
| Medium | [Moving loot](../sMPGWM.Game/Scripts/NetworkSystem/WorldResourceReplication.cs) sends seven positional scalars per drop when the stack is unchanged. The client updates motion in place and retains the item and container. [Protocol 40](../sMPGWM.Game/Scripts/NetworkSystem/Compatibility.cs#L24) requires [resource schema 6](../sMPGWM.Game/Scripts/NetworkSystem/WorldResourceCodec.cs#L14). | [Partial collection, removals, late joins and chunk validation](../sMPGWM.Tests/NetworkSystem/WorldResourceReplicationTests.cs) |
| High | [World restoration](../sMPGWM.Game/Scripts/WorldSystem/GameWorld.Accounts.cs) preserves the economy world ID. The [LAN client](../sMPGWM.Game/Scripts/NetworkSystem/LanReconnectCredentials.cs) derives its world-specific credential from a persistent private ID, recovering the same wallet and fines across client and host restarts. | [Account binding](../sMPGWM.Tests/WorldSystem/PlayerAccountTests.cs), [client ID storage](../sMPGWM.Tests/NetworkSystem/LanReconnectCredentialsTests.cs) and [multi-process restoration and payment](../sMPGWM.Tests/NetworkSystem/LanAccountRestorationScenario.cs) |

**Account lifetime.** The host captures the world after remote players have disconnected. Steam uses the verified Steam ID. LAN clients save one random ID in `user://lan_client.id`. A separate user directory receives a new identity. An invalid ID file stops the join, while a missing file creates a new ID. The [client restart test](../sMPGWM.Tests/NetworkSystem/StationTransportTests.cs) checks both a returning player and a second profile. Protocol 40 carries the LAN credential on the spawn request and removes it from wallet messages.

## Initial fixes in the working tree

| Area | Failure and change | Regression coverage |
| --- | --- | --- |
| Reliable weapon settings | A movement baseline request between command acceptance and the next physics step erased pending weapon changes. [Recovery](../sMPGWM.Game/Scripts/NetworkSystem/SynchronizationCoordinator.cs#L377) now resets movement only. Changing control, respawning or leaving still clears pending settings. | [Recovery before the next host step](../sMPGWM.Tests/GamePlaySystem/RestoredSessionTests.cs#L145) and [LAN station fines](../sMPGWM.Tests/NetworkSystem/StationFineTransportScenario.cs) |
| World capacity | [Automatic spawns](../sMPGWM.Game/Scripts/WorldSystem/AgentSpawner.cs#L41) reserve space for all ten player slots. [Topology updates](../sMPGWM.Game/Scripts/WorldSystem/GameWorld.cs#L281) release departed IDs before adding replacements while keeping the old ships alive for the control handoff. This avoids temporarily exceeding 128 entities. | [Late joins](../sMPGWM.Tests/ShipSystem/EnemySpawningTests.cs) and [full world replacement](../sMPGWM.Tests/NetworkSystem/WorldTopologyTests.cs) |
| Ability stacks | Replacing a single stack when the existing count exceeded an alias's lower limit produced a snapshot the client rejected. [Stack admission](../sMPGWM.Game/Scripts/AbilitySystem/ShipEffectState.cs#L68) now rejects that cast without mutating active effects. At the limit it still replaces the oldest stack. | [Snapshot round trip](../sMPGWM.Tests/AbilitySnapshotTests.cs#L14) |
| Restored stations | Trader inventories could attach to the previous item store. [Restoration](../sMPGWM.Game/Scripts/WorldSystem/GameWorld.Restoration.cs#L313) installs the staged store before building station inventories and restores the previous store on failure. | [Purchases and restocking](../sMPGWM.Tests/EconomySystem/TraderPopulationTests.cs) and [retry after failure](../sMPGWM.Tests/WorldSystem/SpaceStationRestorationTests.cs) |
| Ship state | [Installing a weapon with power off](../sMPGWM.Game/Scripts/ShipSystem/ShipRuntime.Equipment.cs#L36) starts its reload from the transfer tick when simulation has yet to advance. [Revival](../sMPGWM.Game/Scripts/ShipSystem/ShipController.cs#L212) no longer replays a fatal hit flash. | [Reload deadlines](../sMPGWM.Tests/WorldSystem/WeaponReloadRestorationTests.cs) and [salvage revival](../sMPGWM.Tests/ConsumableTargetingTests.cs) |
| Mod authoring | [Designer validation](../tools/game_data_designer/validation.py#L240) now rejects competing producers and dependency cycles among automatic single-output recipes at each station. Recipes with additional outputs remain manual. The Pirate Station T1 description now matches its fighter spawners. | [Designer runtime rules](../tools/game_data_designer/tests/test_runtime_rules.py) and bundled data validation |

## Coding guidelines and cleanup

- Scanned 488 C# files present in the working tree that differ from local `main`. Primary types, file names and namespaces matched. Added lines showed no new explicit LINQ usage or custom Godot signal declarations in the checks. The 18 test-support IDs in affected files have named consumers. All 32 IDs in game scripts were unique.
- [Input sampling](../sMPGWM.Game/Scripts/InputSystem/InputController.cs) reuses Godot action names and drops unused menu state. The [allocation test](../sMPGWM.Tests/UiSystem/MovementInputTests.cs#L164) measures zero managed bytes on the calling thread over 120 warmed samples. This measures only the sampling loop.
- Simplified hotbar lookup, removed a test-only duplicate inventory projection and consolidated combat node setup and cleanup. Narrowed presentation diagnostics to the tests that consume them.
- Projectile, shot and tool queues share buffer creation. [World resource publication](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.WorldResources.cs#L24) skips serialization when no peer is receiving the world. The inspected combat and resource messages retain positional arrays or byte buffers, scalar fields and numeric references. The simulation remains at 60 Hz and the network at 30 Hz. Both peers must use the current protocol.

## Moving loot measurements

The [codec test](../sMPGWM.Tests/WorldResourceCodecTests.cs#L37) compares 32 drifting drops sent as full stacks and as motion updates. Each tick includes one encode and one decode for each simulated remote player. Serialized bytes are summed over recipients. The managed allocation count covers the codec on the calling thread. Transport headers, network latency and rendering are excluded.

| Players including host | Full stack bytes | Motion bytes | Full stack managed bytes | Motion managed bytes |
| ---: | ---: | ---: | ---: | ---: |
| 5 | 12,672 | 7,552 | 93,392 | 13,008 |
| 10 | 28,512 | 16,992 | 200,512 | 27,968 |

Motion updates reduced serialized bytes by about 40% and managed allocations by about 86% in both cases.

## Verification

| Check | Result |
| --- | --- |
| Clean build and default .NET suite with Godot 4.7.2 | Zero build warnings or errors. All 1,063 cases passed, including the four embedded headless groups and nine rendering checks. |
| Explicit integration cases | All nine ENet scenarios, the designer export, the combat profile and the drone host check passed. The movement recovery regression and the LAN restoration scenario also passed in focused runs. |
| Designer and data | 100 Python tests and 47 Node tests passed. The validator accepted 612 definitions in 60 documents. |
| Git whitespace checks | Both `git diff --check main...HEAD` and `git diff --check main` passed. |

The [combat profile](../sMPGWM.Tests/CombatPresentationProfile.cs) ran for 300 frames with ten simulated ships and four stations on an RTX 4060 Ti using D3D12.

| Run | First combat frame | Subsequent median | Subsequent p95 | Host encoding p95 |
| --- | ---: | ---: | ---: | ---: |
| With the drone host check in the same suite | 23.054 ms | 16.673 ms | 19.319 ms | 0.117 ms |
| Combat alone | 17.101 ms | 16.671 ms | 17.068 ms | 0.104 ms |
| After adding persistent LAN identity | 24.579 ms | 16.662 ms | 16.884 ms | 0.115 ms |

Both audio pools reached 24 voices. In all three runs, all 225 local shots and 225 local impacts started. The pools combined 10 remote shots and 294 impacts, and dropped 1,642 weapon and 1,214 impact requests under sustained fire. The visual effect queues reported no drops.

The median was close to the 16.67 ms frame budget. The 95th percentile exceeded it in each run. These are local measurements of rendering and selected encoding work. LAN scenarios used up to four processes. A live Steam session, sustained ten-peer timing, a listening test with real audio output and balance playtesting remain unverified.
