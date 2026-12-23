# sMPGWM — Project Overview

## Description

**sMPGWM** stands for **some Multiplayer Game With Modding** and is the project's working title.

sMPGWM is a **2D top-down coop multiplayer space shooter** developed in **Godot with C#**. The engine uses **GodotSteam**, and networking uses **GodotSteam MultiplayerPeer**.

## Development Stack

| Component | Technology |
| --- | --- |
| Game engine | Godot 4.7.2 |
| Programming language | C# |
| Steam integration | GodotSteam |
| Multiplayer transport | GodotSteam MultiplayerPeer |
| Primary IDE | JetBrains Rider |
| Primary art tool | Aseprite |
| Genre / perspective | 2D top-down multiplayer space shooter |

## Coding Guidelines

- Keep comments minimal and useful; never include icons or emojis in code comments.
- Prefer `var` when type inference is possible and practical.
- Avoid LINQ operations; prefer straightforward loops.
- Prefer arrays and efficient, allocation-conscious implementations where appropriate.
- Favor fast, clear implementations without unnecessary overhead.
- Use one file per class/enum/record except for internal classes that are embedded in another class. Exception: Icons.*
- Each file should reflect its namespace, so that it can be properly imported!

## Runtime and Networking

- **Frame rate:** Locked at 60 FPS.
- **Network tick interval:** Every second local physics step (30 Hz at 60 physics steps/second).
- **Authority model:** Host-authoritative multiplayer.
- **Session scale:** Co-op, typically 5 players and at most 10.
- **Performance:** Keep the 30 Hz network cadence stable at this scale. Avoid unnecessary recurring allocations, reuse storage where useful, and do not explicitly force garbage collection. Measure timing and GC impact; an absolute absence of automatic GC is not required.

### Multiplayer Terminology

- **Host:** The authoritative main player.
- **Client:** A non-host player, when discussed in their own local context.
- **Host dummy:** The representation of the host in another player's local context.
- **Client dummy:** The representation of a client in another player's local context.

### Session Lifecycle

Each participant's local session has two main phases after pressing **Host** or **Join**:

| Phase | Lifecycle state name | Description |
| --- | --- | --- |
| **Session Initialization** | `Initializing` | Load and validate YAML gameplay definitions, establish networking, build or synchronize the world, and prepare the local player's ship, inventory, equipment, hotbar, and interface bindings. The loading screen remains visible and gameplay controls remain inactive. |
| **Gameplay** | `Playing` | Begin once initialization succeeds and the local player can interact. Hide the loading screen, enable gameplay controls, and continue normal gameplay and network synchronization. |

Use **`SessionReady`** as the name for the event marking the transition from Session Initialization to Gameplay. Readiness means all required local setup and, for a joining client, initial synchronization and host join confirmation have completed; a network connection alone is not sufficient.

These phases describe each participant's **local session lifecycle**, not a shared phase for the entire multiplayer session. A joining client can be `Initializing` while the host and existing players remain `Playing`.



## World population and starting content

Celestial resources are assigned by `GameType` in `assets/game_data/entities/worlds/celestial_resources.yml`. Definitions sharing a type share the same resource list; missing mappings and empty lists mean no resources. Definition IDs identify visual definitions, while numeric body IDs identify runtime instances. `RequiredPlanets` in `worlds/universe.yml` selects a game type; generation chooses eligible visual definitions using their weights. The required `SupportsSpaceStation` flag on a celestial definition controls which planets receive service stations. Changing station eligibility changes multiplayer compatibility without changing celestial placement or visual variation. The star map shows resource display names for discovered celestials. Resource mappings are copied to `user://config/worlds/celestial_resources.yml`; `reload_config_on_start` refreshes the user copy from bundled data.

Gameplay YAML fields use PascalCase. Identifier values, dictionary keys representing identifiers, node names, and shader uniforms keep their original spelling. JSON Schema keywords retain their standard spelling.

The host supplies the session parallax factor, used for both visual projection and gameplay footprints (`radius / factor`). Celestial gameplay residency follows chunks while visible-camera requests and chunk prefetch share one texture cache. Sun exposure is configured by `sunExposure` in `assets/game_data/entities/behaviour_definitions.yml`: the default `ContinuousDamage` uses `laser`, a maximum of 150 damage per second, and linear inward falloff. Damage follows the existing shield and combat rules.

`DevelopmentWorldFixture` sets up player spawn grids and starting loadouts. With `use_dev_spawning_fixture=true`, the host also places one `pirate_station_t1` near the starting planet. Look north of the spawn point first. Placement searches clockwise for an opening when another body or station blocks that direction. Asteroid generation reserves space for stations, hub approaches, player spawns, and fighter launches.

The host assigns new players to spawn grids in round-robin order and tracks a separate slot index for each grid. `use_dev_loadout` selects the development ship loadout. Respawning keeps the ship’s equipment and cargo.

In-memory world capture preserves the next player spawn index, station spawner timers, and live ship assignments. When restoring a custom scenario, supply `NetworkStartupData.Population` again so later joins use the same player grids. Otherwise the session uses the configured development setup.

Asteroid fields are part of every generated world. Their counts, density, clearances, and placement controls are authored in `assets/game_data/entities/worlds/asteroids/asteroid_fields.yml`; resource and hardness ranges remain in `asteroid_types.yml`. Runtime regeneration, layout-bank size, preparation, pool, and transfer limits belong to `[asteroids]` in `config/config.cfg`. `max_instances_per_field` caps the final count in one field, including all layers, and is shared by generation, restored-state validation and network admission. The YAML `AsteroidCount` range is per layer; with `Layers: 2`, a range of 150?300 produces 300?600 asteroids. Raising this cap does not raise the separate body, shape or layout-memory budgets. The bundled native budgets cover the Large/Many maximum population with headroom; these are safety ceilings, not allocation targets. Only nearby fields become resident. Empty prewarmed pool bodies have no collision-shape nodes; a body creates the nodes required by its assigned appearance and retains them for reuse. `AsteroidPool.ShapeNodeCount` reports actual created nodes, while `ShapeCapacity` remains the per-body worst-case bound used for admission. `use_dev_map_reveal` and `use_dev_asteroid_reveal` set the initial development-only reveal switches in the in-game star map. Both switches change visibility without granting earned discovery.

Player loadouts select their starting cargo through two YAML catalogues.

| Packaged default | User override | Contents |
| --- | --- | --- |
| `assets/game_data/entities/loadouts/loadouts.yml` | `user://config/loadouts/loadouts.yml` | Equipment slots, weapon groups, selected abilities, starting inventory reference |
| `assets/game_data/entities/loadouts/starting_inventories.yml` | `user://config/loadouts/starting_inventories.yml` | Cargo item IDs and quantities |

Set `config.reload_config_on_start` to `false` before modifying user overrides; when enabled, startup replaces them with packaged defaults. Missing files are copied from the packaged defaults. The adjacent schema files document the supported fields. Both catalogues participate in normal gameplay compatibility checks, so multiplayer peers need matching content.

Player spawners select a loadout ID. The default `starter` loadout equips a Vulcan Mk1 and an Electromagnetic Deflector with Shield Recharge. Its inventory starts empty. The `development` loadout equips a Plasma Mk1 and a Shield Blocker Mk1 and uses the `development` inventory. Both start with an empty `SelectedAbilities` list.

An equipment entry uses `Slot` and `ItemId`, weapon groups list slot keys, and a selected ability specifies `AbilityId`, `Kind`, and `Key`. Starting inventory entries use `ItemId` and `Quantity`. Several loadouts can reference the same inventory definition. Missing or unknown inventory references fail during definition loading.

Both loadouts equip `basic_radar_scanner` in the `radar_scanner` slot. The development inventory includes the basic and advanced units from `items/radar_scanner.yml`. Each has mass 8 and shares one `Range` value for detection and selected-target scanning. The basic scanner draws 15 energy per second for 3850 range. The advanced scanner draws 20 for 4050 range.

Example fields within the existing starter loadout entry:

```yaml
Id: starter
StartingInventoryId: development
```

Cargo quantities describe the inventory after equipping: equipping one weapon does not subtract from the configured cargo quantity. The shared C# applicator validates and equips the definitions through existing item-transfer rules. Modifying a starting definition affects newly created ships; it does not rewrite existing or restored ships.

### Ship presentations

Each entry in [ship_definitions.yml](assets/game_data/entities/ship_definitions.yml) and [enemies.yml](assets/game_data/entities/enemies.yml) selects an `Id` from [ship_presentations.yml](assets/game_data/entities/ship_presentations.yml) with its top-level `PresentationId`. Ships and enemies can share a presentation while keeping their own names, descriptions and stats.

A presentation defines the ship texture, optional explosion, tool offset and ordered weapon offsets. Weapon and turret mounts use offsets from the texture center. To place a mount at the center of a pixel, add 0.5 to each zero-based pixel coordinate and subtract half the texture size. The frigate’s four central mount pixels form a single pivot at `[11, 0]`. Thruster endpoints use the original pixel coordinates.

Set `ColliderType` to `provided` and supply a polygon in `ColliderPoints`, or use `generated` to derive the polygon from the texture. Editing a presentation affects every ship that uses it. The local override is `user://config/ships/ship_presentations.yml`.

### Space stations

Each entry in [space_station_definitions.yml](assets/game_data/entities/space_station_definitions.yml) selects a `PresentationId` from [space_station_presentations.yml](assets/game_data/entities/space_station_presentations.yml). The four service stations share `standard_station`. Both pirate tiers share `pirate_station`, which has four turret mounts and no docking hubs. T1 leaves the mounts empty. Each presentation defines the texture, generated collider and optional `ExplosionId`. The optional `HubPoints` and `TurretPoints` lists use pixel offsets from the texture center, with positive Y pointing down. To launch ships, set the station’s optional [`SpawningDefinitionId`](#enemy-ships).

The station definition sets `FactionId`. Zero is neutral, matching positive IDs are allied and different positive IDs are hostile. Players belong to faction 1 and both pirate stations and their ships belong to faction 2.

Only stations with hubs offer landing communications or issue fines. Select a station and press **C** to call it. If your weapons are active, switch them off with **X** and call again. Press **1** to ask for landing permission. Once the station grants clearance, fly into the green landing area and press **1** to land. You can close communications with **C** and reopen them while your clearance is valid.

After landing, press **1** to board. **Esc** returns to communications while your ship stays docked. You can board again or press **C** for **Cancel (Take Off)**. Flight controls stay locked from the start of landing until the host confirms takeoff.

Stations track damaging hits to the hull or shields separately for each player. They forgive up to `ToleratedHits` and reset that count after `HitResetTime` milliseconds without a hit. The next hit over the limit triggers a cease-fire call and revokes landing clearance. To restore access, request landing permission in Communications, pay the displayed `LandingFine` in credits, then request permission again.

### Automatic turrets

Set `TurretPoints` on a ship or station presentation and assign one item from [turrets.yml](assets/game_data/entities/items/turrets.yml) per point in the definition's `TurretIds`, in the same order. Up to 16 mounts are supported. Omit `TurretIds` or leave it empty to keep the mounts unarmed. Turrets have no inventory tab, crafting recipe or loot drop.

Each turret tracks the nearest living, uncloaked hostile ship in range. The host resolves shots using the weapon's cadence, energy cost and hitscan collision rules. `pirate_station_t2` mounts four `laser_turret_mk1` items. Their `TurretPresentationId` selects the sprite, pivot and muzzle offsets in [turret_presentations.yml](assets/game_data/entities/turret_presentations.yml). The `gun_tower` pivot at `[11, 16]` lies between the four center pixels of the rotating base. Its muzzle offsets are relative to that pivot. The weapon's `PresentationId` selects muzzle, tracer and impact effects in [weapon_presentations.yml](assets/game_data/entities/weapon_presentations.yml).

Idle turret tracking uses displayed positions. On the firing frame the host and clients use the accepted shot direction for that mount, including weapon spread. Shots identify the firing ship or station and the mount index.

Stations and enemies start with full `EnergyStorage`. Their `EnergyRegenerationPerSecond` is the net rate before shots and normal shield regeneration. Station turrets have no additional passive draw. On `pirate_station_t2`, four lasers firing five pulses per second at two energy each use 40 energy per second. Normal shield regeneration uses another 10. The station gains 60 per second, leaving 10 per second to refill its 100-unit reserve.

### Item categories and pickup sprites

Each item's `CategoryId` selects its gameplay rules and the defaults in [item_category_definitions.yml](assets/game_data/entities/items/item_category_definitions.yml). Category IDs are fixed. Recipes must match the category of their primary output. The inventory groups categories by `TabCategoryId`. Hulls and shield generators appear in Modules. Each item keeps its inventory `Icon` independently of the pickup sprite.

Resources, shards and stardust each select a `SubcategoryId` within their category. Each subcategory has a `DropPresentationId` pointing to [item_drop_presentations.yml](assets/game_data/entities/item_drop_presentations.yml). Other categories select a presentation directly. Drones and kits remain separate categories on the Consumables tab.

Each presentation specifies a PNG `TexturePath` and an optional `Tint` of three RGB channels from 0 to 1. The six metals share one ore texture and use different tints. Multiple subcategories can share a presentation when they need the same texture and tint. Omit `Tint` to preserve the PNG's original colors. See the [titanium example](../docs/item-drop-visuals-handoff.md) and [Designer instructions](../tools/game_data_designer/README.md#edit-item-categories-and-pickup-sprites).

The game currently spawns and replicates only resource pickups. They glow orange. Other categories appear with a red glow in rendering previews. Changing a sprite leaves pickup eligibility, pickup range and inventory behavior unchanged.

#### Installing a Designer bundle

1. Close the game and back up any local overrides. On Windows, `user://` is `%APPDATA%\Godot\app_userdata\sMPGWM\`.
2. Keep `reload_config_on_start = false` under `[config]` in the packaged [config.cfg](config/config.cfg) and any existing `user://config/config.cfg`. The shipped default is false. Enabling it replaces user data with the packaged defaults on startup.
3. Copy the contents of the versioned export directory into `user://`, merging `config/` and any `item_drops/` directory. Replace older development YAML with a complete current bundle or set it aside so the game can seed missing files. For later artwork-only edits to the same catalogue, update `user://config/gameplay/item_drop_presentations.yml` and any referenced PNGs.
4. Restart the game after installing or changing artwork. Bundled textures use `res://assets/world/item_drops/<file>.png`. Loose PNGs go directly under `user://item_drops/<pack>/`, where pack names use letters, digits, underscores or hyphens. Each loose PNG may be up to 4 MiB and 1024 pixels per axis. The game decodes these files at startup without a Godot import or rebuild.

Multiplayer compatibility checks include the category and presentation YAML. Loose PNG bytes are excluded. Install the same bundle on each peer to see the same artwork.

### Music and volume

Open **Settings → Audio** from the start menu or in game. Master controls the full mix. Music and Sound effects each feed Master. All three sliders preview immediately, and 0% mutes the bus. Save writes the levels to `user://config/config.cfg`. Closing Settings discards the preview.

The [Godot bus layout](default_bus_layout.tres) routes Engines, Weapons, Explosions, Impacts, TargetHits and Abilities through Sound. Each effect bus has its own ten-band EQ. Weapons, Impacts and TargetHits independently compress peaks above −19 dB at a 2:1 ratio after EQ. Sound and Music feed Master directly. A limiter on Master caps the combined peak at −1 dB.

The `[audio]` section of [config.cfg](config/config.cfg) sets the default percentages and playback gains. All engines use `engine_gain_db` (+8 dB by default). Local and remote player ships also receive `player_engine_trim_db` (+0.42 dB, about 5% more linear volume). Remote and AI engines receive a 6 dB cut before distance attenuation.

`weapon_gain_db` (−2 dB by default) applies to shots and impacts, including rockets. The local settings `weapon_fire_trim_db` and `weapon_impact_trim_db` add separate adjustments by weapon presentation ID. Unlisted presentations receive no extra adjustment. The Vulcan uses an additional −5 dB for both firing and impacts.

The host marks direct contacts with live ships and stations in the existing shot and projectile flags. Only the shooter hears these impacts through TargetHits. The sound stays at the contact point with reduced stereo panning and at most 2.5 dB of distance loss at the moment of contact. The cue confirms contact even if damage is blocked. Scenery, wrecks and other players' impacts retain ordinary spatial audio through Impacts or Explosions. Splash damage adds no extra cue.

[music.yml](assets/game_data/entities/music.yml) defines three shuffled, looping playlists. `Intro` plays in the menu and during loading. Gameplay starts with `Peaceful`. A confirmed shot or projectile launch near the local player starts `Combat` if a visible hostile ship or active hostile station is also within `combat_radius_px` (1,200 pixels). When the last hostile leaves, `combat_release_seconds` (4.5 seconds) elapse before the music returns to `Peaceful`. Audio settings and playlists are local to each player.

Keep `reload_config_on_start = false` to preserve saved levels and modded playlists. Edit `user://config/music.yml` and restart. Each list accepts 1–64 unique paths to Ogg Vorbis tracks. Use the exact case of imported paths under `res://assets/audio/music/` or put custom tracks under `user://music/` and list them as `user://music/my_track.ogg`. The playlist handles looping. A broken playlist disables music and logs the error.

### Kits and drone swarms

The host sends one event per accepted consumable use. Clients animate it locally, and a session reset or movement recovery clears the presentation. Joining a session does not replay earlier uses. The Consumables tab groups [drones](assets/game_data/entities/items/drone.yml) and [kits](assets/game_data/entities/items/kit.yml). Set `EffectColor` in either file to three RGB channels between 0 and 1. Drones require `Targets` and may specify `AffectedTargets`. Kits always target the user and omit both fields.

Kits always target your own ship. Health restores up to 35 health, shield restores up to half of maximum shield while active, and energy restores up to 10% of maximum stored energy. Each has a three-second cooldown. All five kits send a stream of particles upward for 1.4 seconds. The stream follows the ship as it moves and stays upright during turns. The 64 pooled GPU emitters share a baked spark texture and two shader materials.

Each drone use launches six drones from the caster's tool fixture. They fan out and sweep across the moving hull at different speeds, firing short pulses as they pass. Instant repair and salvage use a two-second animation. Timed drones follow the configured behaviour lifetime and stop if the effect is removed. Ship preparation samples opaque hull pixels for beam contacts. One prewarmed `MultiMeshInstance2D` draws up to 128 swarms with one shader quad per drone.

### Explosions and sound effects

Set `ExplosionId` on a ship or station presentation to choose a row in [explosion_definitions.yml](assets/game_data/entities/explosion_definitions.yml). Each row defines the sprite sheet, frame timing, scale and optional `SoundId`. The ID selects a group in [sound_effects.yml](assets/game_data/entities/sound_effects.yml).

| Presentation | ExplosionId | SoundId |
|---|---|---|
| All bundled ships and enemies | `explosion_red` | `explosion_destruction_ship` |
| `standard_station` and `pirate_station` | `explosion_big` | `explosion_destruction_space_station` |

Omit `SoundId` for a silent animation or `ExplosionId` to disable both destruction effects. Station presentations, explosion definitions and sound effects use local overrides under `user://config/gameplay/`.

Each sound group has a unique `Id` and a list of Godot resources in `SoundPaths`. The game loads each resource once at startup and plays it through positional audio players. Groups with several recordings skip the last clip on each play. Optional `PitchScales` work the same way for pitch. The SMG and heavy cannon each have one recording and use `[0.96, 1, 1.04]` to vary their shots.

Disable looping on one-shot sounds such as weapon fire, impacts, explosions and tool pulses. Preparation rejects looping WAV, MP3, Ogg Vorbis and playlist streams in these roles. The mining hum, drones and shield recharge have dedicated playback lifetimes.

Each positional one-shot pool has 24 voices. Sounds at least 1,600 pixels from the listener are culled except for the player's own direct target hits. When the pool fills, a nearer sound can replace a voice in a more distant 400-pixel band. The local player's weapon and impact sounds take priority over other ships for the first 15 ticks. After 15 ticks, sounds in the same band can reuse a voice. At distances of 400 pixels or more, simultaneous remote shots or impacts share a voice when they use the same sound group, gain, position and audio bus. Pool metrics include local starts, combined cues, peaks, culling, preemptions and dropped cues by audio bus.

The `ShipSounds` section assigns `ShieldDownId`, `ShieldRechargeId`, `ShieldUpId` and `WeaponSystemToggleId`. Ship and station shields repeat the recharge sound during downtime. Shield recovery, destruction or removal stops it. Weapon systems play the toggle sound on both activation and deactivation.

`ShipSounds.DronesId` selects the servo clips for all drone types. Eight positional voices on the Abilities bus follow the nearest active swarms within 1,600 pixels. Each swarm uses one voice from launch until it expires or leaves audible range.

`ShipSounds.KitsId` selects one group for all kits. Each audible kit use plays one clip on the Abilities bus, cycling through `SoundPaths` in order.

Only the player who collects a dropped item hears `ShipSounds.ItemPickupId`. The local `[audio]` setting `item_pickup_gain_db` adds 9 dB by default before the Abilities bus EQ. Nearby players hear `ShipSounds.MiningBreakLooseId` at the asteroid when it releases loot. Each group picks a random clip from its `SoundPaths` and avoids the last clip when alternatives are available.

All ships share `LandingId` for touchdown and `TakeOffId` for lift-off. Each entry in [ship_presentations.yml](assets/game_data/entities/ship_presentations.yml) selects its own `EngineMode` and engine sounds. The optional `Thrusters` list defines each nozzle by two inclusive pixel coordinates on the texture.

The `alien_fighter` uses `simple` mode. While moving, it fires both thrusters and plays a single loop, `engine_d_med`, selected by `EngineCruisingId`. Both stop when the ship comes to rest.

The movement system determines each ship's flight state at every physics step. Player ships use `complex` mode and crossfade between four Engine C loops. On `fighter_m` the rear jets fire only during forward thrust.

| Flight state | Ship presentation field | Engine C clip | Rear exhaust |
|---|---|---|---|
| `Idle` at rest | `EngineIdleId` | Low | Off |
| `Floating` while moving without thrust | `EngineIdleId` | Low | Off |
| `Accelerating` under forward thrust | `EngineAcceleratingId` | High | Yellow-orange |
| `FlyingMaxSpeed` near top speed under forward thrust | `EngineCruisingId` | Med | Slightly shorter, dimmer and more orange |
| `Afterburning` under boosted forward thrust | `EngineAfterburnerId` | Max | Full-length blue jet with a bright cyan core |

Cruise starts at 97% of normal top speed. With thrust held, speed must stay below 85% for 12 consecutive physics steps (0.2 seconds) to return to acceleration. Holding **Space** with **W** activates the afterburner at any speed, including while strafing. Movement snapshots carry the flight state, input direction and cruise counter so local prediction and remote playback use the same transitions.

### Maneuvers and thrusters

`ShipPresentation.Maneuver` selects which jets fire. `ShipPresentation.FlightState` controls the intensity of the main engine. On `fighter_m`, the larger side nozzles serve as both yaw and strafe thrusters.

| Maneuver | When it applies | Active jets |
|---|---|---|
| `None` | At rest or drifting with a steady heading | None |
| `TurnLeft` | Turning counterclockwise without thrust | North yaw only |
| `TurnRight` | Turning clockwise without thrust | South yaw only |
| `Forward` | **W** with a steady heading | Rear pair |
| `Forward` + `TurnLeft` | **W** and a counterclockwise turn without strafing | Rear pair and north yaw |
| `Forward` + `TurnRight` | **W** and a clockwise turn without strafing | Rear pair and south yaw |
| `Reverse` | **S** | Front pair beneath the hull |
| `StrafeLeft` | **A** | South yaw and south side |
| `StrafeRight` | **D** | North yaw and north side |

Forward turns use one yaw jet during acceleration, cruise and afterburning. It switches off when the heading stops changing. Strafing or reversing takes priority over turning. For example, **W** + **A** fires the rear pair and both south jets regardless of turn direction. **S** + **A** fires the front pair and both south jets.

The optional `ReverseThrusters` spans run top to bottom. The optional `YawThrusters` and `SideThrusters` spans run left to right under `North` or `South`. Each small jet reaches about 12 pixels. Reverse and strafe share one `EngineCruisingId` loop (`engine_c_med` on `fighter_m`). Turning alone keeps the idle sound.

### Weapon and tool presentations

Each weapon or tool uses its own `PresentationId` to select a profile in [weapon_presentations.yml](assets/game_data/entities/weapon_presentations.yml). Editing `smg_standard` changes the effects for every weapon that uses it. To change only one heavy weapon, copy the profile, give it a unique `Id`, then set that weapon's `PresentationId` in [heavy_weapon.yml](assets/game_data/entities/items/heavy_weapon.yml) to the new ID. Resource names and folders are independent of the ID.

| Collection | Used by | Resources |
|---|---|---|
| `WeaponPresentations` | Light, medium and heavy weapons, automatic turrets and `Weapon` in `enemies.yml` | `FireSoundId`, `MetalImpactSoundId`, `ShieldImpactSoundId`, `Muzzle`, `Tracer` or `Projectile`, `Impact` or `ImpactExplosionId` |
| `ToolPresentations` | Mining and repairing lasers | `BeamScenePath`, `BeamShaderPath`, optional `PulseSoundId` and `MiningLoopSoundId` |

The host's contact result selects the shield or metal sound, including the hit that drains the last shield charge. Rockets and heavy cannons assign the same group to both fields. An `ImpactExplosionId` contributes only the animation to a weapon hit. Its own `SoundId` still plays when that explosion is used for ship or station destruction.

Every weapon sprite uses the same settings. For example, the `heavy_canon_standard` profile uses this block for its 352×32 projectile sheet.

```yaml
Projectile:
  TexturePath: res://assets/vfx/projectiles/projectile_heavy_canon_standard/projectile_heavy_canon_standard.png
  Columns: 11
  Rows: 1
  FrameCount: 11
  FramesPerSecond: 25
  Offset: [-5, 0]
```

- Set `TexturePath` to an imported Godot texture. To crop it first, add `Region: [x, y, width, height]` in pixels from the top left. Omit `Region` to use the whole sheet.
- Divide the selected area into equal cells with `Columns` and `Rows`. Here each frame is 32×32. `FrameCount` selects cells from left to right, then top to bottom. Leave unused cells at the end. For a static sprite set all three values and `FramesPerSecond` to 1.
- `Offset` moves the centered sprite by `[x, y]` pixels in local coordinates. Positive X moves forward and positive Y moves down before rotation. The example moves the bright center at (21, 16) back five pixels to the fixture.
- `Muzzle` and `Impact` play once for `FrameCount / FramesPerSecond` seconds. A hitscan profile needs `Tracer` and `TracerDurationMs`. A projectile profile needs `Projectile`. Both flight animations loop during travel. Animation speed and offset leave the simulated path and contact time unchanged.

Optional profile fields `MuzzleShaderPath`, `TracerShaderPath`, `ProjectileShaderPath` and `ImpactShaderPath` select a `canvas_item` shader for the matching sprite. Use `MuzzleCapacity`, `TracerCapacity`, `ProjectileCapacity` and `ImpactCapacity` to set the number of simultaneous effects for each role in the profile.

For glowing shots, set `TracerShaderPath` or `ProjectileShaderPath` to `res://assets/shaders/tracer_glow.gdshader`. The sprite's `GlowStyle` selects the effect. The default `Energy` style uses the strongest color accent in the sheet for laser and plasma. The SMG uses `Bullet` for a narrow amber streak. The heavy cannon uses `Shell` for a hot nose and a widening orange wake behind the animated slug. Leave room for the wake in each shell frame.

The game bakes the glow into each frame at startup. Profiles with the same texture, crop, grid and glow style share the baked texture and material during warmup and combat. Keep the original sprite offset when adding glow.

The catalogue can use up to **64 MiB (67,108,864 bytes)** for baked RGBA8 glow textures. Startup checks the combined size before reading any glow pixels. Each unique sheet costs `4 × (crop width + columns × horizontal padding) × (crop height + rows × vertical padding)` bytes. Total padding per cell is 64 × 24 pixels for Energy, 24 × 10 for Bullet and zero for Shell. The full grid counts even when only one frame plays. Pool capacities, animation speed and offsets do not multiply this cost. The four bundled sheets use 75,040 bytes. Source images, driver overhead and temporary buffers consume additional memory.

The shared `shader` tool profile uses a `ToolBeamEffect` scene with a `Polygon2D` child named `Beam`. Declare `instance uniform float phase` in the beam shader. Each pulse advances from 0 to 1 independently while all beams in the profile share a material. The `mining` boolean distinguishes cutting strokes from repairs. `MiningColor` and `RepairingColor` supply RGB tints with each channel between 0 and 1.

To mine, stop the ship, activate the mining laser on the hotbar and left-click an asteroid inside the range ring. The asteroid under the pointer has a white outline. The blue crosshair indicates a stationary ship and an eligible asteroid within reach of the tool mount. The scanner can still select a distant asteroid. The host independently checks the target, generation, range and obstructions before extraction. It sends the endpoints of each cut to all players. The hum loops across cuts. Moving, turning or activating the laser again ends mining. Right-click or press Escape to cancel while aiming.

Capturing a host snapshot leaves live tools running. The saved ship drops its mining lock and mining draw while keeping any active repair laser and its energy demand. Restoring the session requires a fresh mining target.

An optional `Polygon2D` child named `MiningImpact` follows the cutting point. It shares the beam shader, receives the same `phase` and `MiningColor`, and sets the `impact` boolean. Its `cut_start` vector points back to the beginning of the stroke in local pixels. The bundled shader uses it to keep a glowing seam and shield ripples on the asteroid as the beam moves.

For local overrides, set `reload_config_on_start` to `false` and edit `user://config/gameplay/weapon_presentations.yml`. Restart the game to load changes. Multiplayer peers need matching YAML and schemas. Each collection supports up to 256 profiles because events carry the row index in one byte.

Startup rejects catalogues requiring more than **8,192 pooled visual nodes**. Count the muzzle, tracer or projectile, and optional impact sprite capacities for each weapon profile. Add 320 shield arcs, 64 sprites per explosion, 192 copies of each beam scene including all its children, 64 kit emitters, 64 disruptive explosion nodes, 32 purge effects and one shared drone mesh node. The bundled definitions use 3,489 nodes. Texture sizes and audio memory vary independently.

During loading, an offscreen viewport draws the ship, shield, thruster, weapon, explosion, kit, drone and beam samples once while the camera settles. It uses shared materials and leaves live effects and sound playback untouched. Kits, drones, beams and weapons use the same local and remote presentation clocks.

### Enemy ships

A station’s optional `SpawningDefinitionId` selects an entry in [spawning_definition.yml](assets/game_data/entities/spawning_definition.yml). Stations that share a definition run their own timers and track their own ships. Omit the field for a station that never launches ships. Only pirate stations use it in the bundled data.

Each entry in `Spawnings` has a unique `SpawningId` within its definition. The host launches up to `Count` ships every `IntervalMs` milliseconds of active station time. The entry’s `MaxSpawned` caps its live ships and must be at least `Count`. The definition’s `MaxSpawned` limits live ships across all entries on a station. It must be at least the number of spawning IDs and may be lower than the sum of their limits.

When several entries are ready, the host fills available slots in YAML order. A blocked entry stays ready until space opens. A partial wave starts a new interval. Destroying the station stops launches and leaves existing ships in play.

The `pirate_station_t1` station uses `pirate_t1` to launch one fighter every 12 seconds, up to two live fighters. The `pirate_t2` definition allows four live ships in total.

| `pirate_station_t2` ship | Launch interval | Live cap per station | Main weapon | Automatic turrets |
|---|---:|---:|---|---|
| `alien_fighter` | 15 s | 2 | Laser | None |
| `alien_frigate_t2` | 60 s | 1 | Heavy cannon | 1 plasma |
| `alien_destroyer_t3` | 90 s | 1 | Guided rocket launcher | 2 laser |

`ShipId` selects an enemy and its tier by `Name` in [enemies.yml](assets/game_data/entities/enemies.yml). The ship takes the station’s faction and the configured `SquadId`. `Radius` adds scatter beyond the two hulls. User overrides live at `user://config/gameplay/spawning_definition.yml` and `user://config/ships/enemies.yml`. Players can only request ships from `ship_definitions.yml`.

Ships launched by the same station with the same positive `SquadId` share player sightings and can support each other. Set `SquadId` to 0 for an independent ship. Each member picks the closest player its squad detects and keeps pursuing while any member can track that player. A hit from a different visible player redirects only the ship that took damage. Cloaking breaks pursuit.

Each enemy requires an integer `Tier` from 1 to 5. The tier sets the rank icon. Combat stats and drops come directly from the same entry. For tier 1, use `alien_fighter`, `alien_frigate` or `alien_destroyer`. Append `_t2` through `_t5` for higher tiers. All five tiers of each class share the same presentation and weapon mounts.

Each enemy defines its own health, armor, mass, movement and shield values. The game adds turret mass to `Mass` before applying the mass class factors for turning, acceleration and braking. The T2 station’s tier 1 fighter turns at 9.6 radians per second, its tier 2 frigate at 6 and its tier 3 destroyer at 2.72.

Each enemy has one built-in weapon that alternates between the fixture points in its ship presentation. `Range` limits when the agent will fire. `HitScan` weapons resolve immediately. `Projectile` weapons use `ProjectileId` for flight and impact behavior. Guided rockets follow the agent’s target. Projectiles with a blast radius require `AffectedTargets` for collateral damage.

`AttackSpeed` sets shots per second. `Weapon.PresentationId` selects the weapon effects and `DamageSource` identifies the damage type. Agents have no equipment or cargo containers. Their definitions set `EnergyRegenerationPerSecond` and `EnergyStorage` directly. Both supply modes charge `Weapon.EnergyPerShot` on each shot. Mounted turrets draw their shot costs from the same reserve.

| Weapon.SupplyMode | Magazine settings | Behavior |
|---|---|---|
| `Ammunition` | Positive integer `AmmoCapacity` and positive `ReloadDuration` in milliseconds | The weapon automatically reloads after the last round. |
| `Energy` | Omit both magazine fields or set them to zero | The weapon can fire without reloading while it has enough charge. |

The tier 1 alien fighter can fire 10 laser pulses per second at two energy each while its reserve lasts. It stores 15 energy and generates 7 per second. Its 55-point shield restores 3 points per second normally or 6 during free recovery after 3000 ms of downtime.

Alien fighter top speeds are 450, 465, 480, 495 and 510 px/s from tier 1 to 5. The optional `BrakeRelativeToTarget` setting accounts for a fleeing target's speed when braking. The bundled fighters leave it off.

The default enemy settings use a 150 ms reaction time and a 250 ms aim delay. Fighters aim at the position they saw 15 physics steps ago. Switching targets during combat resets the aim history. Fighters immediately stop tracking cloaked ships and ignore their radar blips.

```yaml
Abilities:
  - AbilityId: shieldCapacityBoost
    CooldownMs: 30000
    Costs: []
Drops:
  - ItemId: iron_ore
    Quantity: 1
```

Enemy ability entries define their own cooldown in milliseconds and their own costs. A successful cast starts the caster's timer. Zero allows immediate reuse subject to targeting, cost and condition checks. The host spawns the listed resources once on destruction. Use `Drops: []` for no loot. Recycling refills shields, health and ammunition and clears ability cooldowns. Restoring a saved encounter preserves its current timers and ammunition.

## Current Features

### AbilitySystem

Player abilities come from the ship's equipment, inventory, grants, or universal abilities. Agents use the ability list in their enemy definition. Both share the host's `AbilityRuntime` for effect application and cooldown tracking.

The host checks the ability source, caster conditions, target relation, life state, range, and cooldown before applying the effect.

**Contribution to gameplay:** Shield Capacity Boost lets a player support their own ship or a living allied ship within 600 world units. It adds 50 maximum shield for 30 seconds. Normal shield recharge fills the added capacity; activation does not immediately refill shields. Reapplying the boost refreshes its duration rather than stacking additional capacity. When it expires, current shields are reduced to the remaining maximum if necessary. Players activate equipment abilities through the hotbar, select a ship, and can cancel targeting with right-click or Escape.

**Synced: Yes.** Clients send reliable activation requests to the host. The host validates and executes them, then reliably returns success or rejection to the requesting player. Resulting shield values and active effects are distributed through authoritative gameplay snapshots when state changes, on the 30 Hz network cadence. Target selection and the targeting cursor remain local to each player.

During initialization the game prepares supported abilities and connects player targeting and hotbar actions. Restoration recovers active effects and cooldowns with the ship.

**Responsibilities during GamePlay Phase:** Handle ability selection and target validation, submit activation requests, and recheck ownership, equipment availability, caster condition, and target eligibility on the host before applying an effect. Report the outcome to the player. Temporary effects are tracked on the affected ship and expire through the gameplay simulation, with the resulting state synchronized to other players. Targeting is cancelled when the player loses control or the granting equipment is no longer available.

Players send the caster, control generation, target, ability, and source. The host rejects stale control or replaced equipment. Agent actions run directly on the host. Their effects and cooldowns use the shared gameplay snapshots.

The two development fighters belong to the same squad. Each tries to boost its own shield first, then a nearby squadmate whose boost is missing. A successful cast suppresses firing for that step. With both effect duration and cooldown at 30 seconds, fighters usually refresh their own boost when it expires. A fighter that already received a boost from a squadmate can spend its own cast on a companion.

**Agent movement:** Local avoidance blends nearby ships' separation and predicted closest approach into bounded movement input, while combat aiming remains independent. Coincident ships choose stable opposing directions. It uses the normal movement motor and host replication without recurring neighbour-list allocations. The current 96-unit spacing is tuned for the development fighters; this is local steering, not obstacle pathfinding or a collision-free navigation guarantee.

### CombatSystem

**Ownership:** The shared gameplay definitions own the damage-source catalogue. Each player's game loads its own copy. CombatSystem currently has no separate state owned by a player or ship.

**Responsibility:** Define the available damage-source categories and ensure that weapon items and damage-effect definitions refer to valid categories. The current catalogue contains Laser, Physical, and Plasma.

**Contribution to gameplay:** Supplies consistent damage-type labels for weapon and effect data. The implemented scope is currently limited to these definitions and their validation. Hit resolution, damage application, and different damage effectiveness against shields and hull are not implemented combat features.

**Synced: No.** The catalogue is loaded locally rather than sent from the host, and CombatSystem produces no runtime combat events or state to synchronize. Its data is included in the multiplayer compatibility check, which requires matching game data before players can join together.

**Responsibilities during Initialization Phase:** Load and validate the damage-source definitions alongside the other gameplay data. Check that referenced damage sources exist in weapon items and damage-effect definitions. Invalid references prevent definition preparation from completing. Include the loaded data in the session's compatibility check.

**Responsibilities during GamePlay Phase:** Keep the validated damage-source catalogue available for lookup. CombatSystem currently performs no per-frame or per-tick combat processing and does not apply damage to ships.

### EnergySystem

The host simulates each ship's and station's energy reserve. Player ship equipment determines production, consumption and storage capacity. Enemies and stations use the values in their definitions. Mounted turrets draw from their owner's reserve. Clients receive station charge in world resource updates and ship charge in gameplay snapshots.

**Responsibility:** Balance reactor production against equipment consumption, charge or drain the battery, and determine whether powered ship systems can operate. Stored energy stays between zero and the installed battery's capacity.

**Contribution to gameplay:** Reactor output supports the ship's continuous equipment demand. Surplus energy charges the battery, while a shortfall draws from stored energy. While boosting, the engine adds the fixed `AfterBurnerEnergyConsumption` rate from [engine.yml](assets/game_data/entities/items/engine.yml) to its passive `EnergyConsumption`. Upgrades to passive draw leave this extra cost unchanged. If demand exceeds production and the battery is empty, thrust, turning, braking, and shield protection become unavailable. The ship continues drifting, and its shields lose charge while unpowered. Releasing afterburner can restore power if production then covers demand. An empty battery also disables weapons and shield protection until the first positive charge. The HUD shows current energy, storage capacity, and net energy production per second.

**Synced: Yes.** The host updates energy during the 60 Hz gameplay simulation. Changes to stored energy, production, consumption, capacity, afterburner state, and depletion are sent through reliable gameplay snapshots on the 30 Hz network cadence. Clients use the confirmed state for their energy display and powered-system availability. Joining players receive the current state during initial synchronization.

Player ships start and respawn with a full battery. Enemy ships and stations also start fully charged. Restored ships and stations recover their saved reserves. Clients receive the host's initial resource state before gameplay becomes ready.

The starter reactor produces 242 energy per second. Equipped systems draw 230 while idle. The Electromagnetic Deflector uses another 4 per second during normal regeneration, leaving 8 per second for the battery. During free recovery, the full 12 per second goes to the battery.

**Responsibilities during GamePlay Phase:** Update energy as production, equipment demand, and afterburner use change. Recalculate depletion and make the resulting power availability available to movement and shields. Equipment changes update the energy balance and storage limit; replacing or removing the battery clears the ship's stored charge. Keep the HUD and other players informed through the shared gameplay state.

### GameFlow

**Ownership:** Each running copy of the game owns its current phase, loading screen, and scene transitions. Its session coordinator owns the local session's startup and cleanup. The host controls admission to the multiplayer world; each client completes its own initialization before entering gameplay.

**Responsibility:** Guide the player from the start menu through the Initialization Phase into the GamePlay Phase, then handle leaving or ending the session. The visible flow is Start Menu → Loading → In Game → Disconnecting → Start Menu. Gameplay controls remain inactive until initialization succeeds.

**Contribution to gameplay:** Players see loading progress while the game prepares their session and synchronizes their starting state. They enter gameplay with their ship, inventory, equipment, hotbar, and controls connected and ready. Readiness is checked per player, so an existing game can continue while another player joins. Startup or session failures display an explanation and a way to return to the menu.

**Synced: No.** The current phase and loading progress are local. Entry into multiplayer gameplay is coordinated through reliable network messages: clients receive the host's world, movement, gameplay, and item state, acknowledge readiness, and wait for the host's join confirmation. Local readiness checks then complete the transition into gameplay. The host enters gameplay once its own startup is complete.

**Responsibilities during Initialization Phase:** Show the loading screen, prepare and validate gameplay definitions and compatibility data, and load the game scene. Construct the session and connect the player interface to the world and gameplay systems. Start hosting or connect to the host, establish the player's ship and loadout, and receive authoritative state when joining as a client. Verify that the local ship, inventory, equipment, and hotbar are ready, then activate synchronization. Only after these steps succeed does loading end and the GamePlay Phase begin. A failed initialization stops and cleans up the partially created session.

**Responsibilities during GamePlay Phase:** Keep the local session active so players can control their ships and use gameplay features while the gameplay and networking systems run. Handle requests to leave, return to the menu, or quit the game. On departure or session failure, disable gameplay and release the session's network connection, world objects, and interface bindings. Failures show a return-to-menu message; a normal departure returns to the start menu.

### InventorySystem

**Ownership:** Each ship owns its inventory and installed equipment. A player accesses the containers of their controlled ship. The host controls actual contents; the controlling player's client receives a synchronized copy. Search, filters, sorting, and visual arrangement belong to the local player's interface.

**Responsibility:** Manage the player's carried-item container and provide an up-to-date view of its contents and available slots. Work with ItemSystem and the equipment system when the player combines stacks or moves items between inventory and equipment.

**Contribution to gameplay:** Players can browse a scrolling inventory alongside their ship's equipment, search by item name, filter by category or weapon size, and sort by name. The unfiltered All view also allows a custom arrangement. Drag-and-drop or click-to-place lets players arrange items, combine matching stacks up to their stack limit, and equip or unequip compatible items. Excess items remain in the source stack when a merge fills the destination. Ordinary inventory rearrangement changes the local visual layout. The inventory begins with 128 slots and can expand as items are created.

**Synced: Yes.** Clients send reliable transfer requests to the host, which checks ownership, current contents, and placement rules. The host reliably sends the resulting inventory and controlled ship's equipment to their owner. Changed contents are published on the 30 Hz gameplay network cadence, and transfer replies include a fresh snapshot before the result. Other clients do not receive that player's personal inventory contents. Display filters and layout remain local.

**Responsibilities during Initialization Phase:** Create the player's inventory container, apply the session's starting-item and starter-equipment setup, and connect the inventory interface to the player's inventory and controlled ship's equipment. Joining clients receive authoritative contents before item transfers become available. This prepares the current session's inventory; it does not load a saved inventory from disk.

**Responsibilities during GamePlay Phase:** Keep the carried-item view current, submit stack merges and equipment transfers for host validation, and show confirmed contents and rejected-transfer feedback.

### ItemSystem

**Ownership:** The world owns the session's item store. Each item or stack has an identity, quantity, and one location in an inventory or equipment slot. Item definitions describe shared properties such as category, stack limit, equipment values, and granted abilities. The host controls item changes; each local player owns their hotbar layout.

**Responsibility:** Load and validate item definitions, track item instances and their locations, and perform valid moves, swaps, and stack merges. Supply item information to the interface and equipment properties to the systems that calculate ship capabilities.

Open **Ship Management** and drag equipment from cargo to a compatible cell. The Ship tab includes two high-tech slots. Each accepts a different module type. Drag an equipped active module or shield generator to the hotbar to assign its ability.

The Cloaking Device drops shields, stops active tools and draws 40 extra energy per second. Normal thrust and steering still work. The afterburner key has no effect until the cloak ends. Allies can still target the ship for support. Hostile players with radar in range see a brief blip every two seconds.

Hits still damage the hull. For the first 1,500 ms after activation, the ship stays cloaked through nonlethal hits. After that, the first damaging hit reveals it. The `damage_grace_ms` setting under `[cloak]` in `config/config.cfg` controls this interval.

Firing, switching weapon power, using an ability or tool, or changing installed equipment reveals the ship immediately, even during the grace period. Toggling the device again, landing or exhausting the battery also ends cloak. Shield recharge resumes from zero.

Each tier offers two shield generators with equal mass, capacity and passive draw. A Shield Blocker grants **Shield Block**. Hold its shortcut to reduce incoming damage by 70%, including damage that reaches the hull. Blocking diverts surplus reactor power and drains the battery by 25 energy per second even without incoming fire. A full tier 1 battery lasts four seconds under normal load. Releasing the shortcut, losing the shield or exhausting the battery ends the block. A deflector grants **Shield Recharge**, which restores up to half of an active shield for 20 energy and has a five-second cooldown.

Both types regenerate passively, even under fire. On a tier 1 deflector, normal regeneration restores 4 points per second and free recovery restores 12. The tier 1 blocker restores 5 and 10 respectively. The shield flashes on activation and stays visible while you move and fire.

The Short Range Teleporter previews the ship's hull at the destination. The cursor and outline indicate when the hull would overlap an obstacle. Aiming at a new position or turning the ship refreshes the check immediately. With a stationary aim, the preview checks for moving obstacles every two physics ticks. Click to jump or cancel with right-click or Escape. Placement is checked again on click and by the host. A blocked or out-of-range destination costs no energy or cooldown.

The Tools tab shares five basic or nine advanced fixture positions between lasers and consumable types. Each mounted laser occupies one position. Drag a consumable stack to an empty consumable cell to select its type. Stacks stay in cargo. Drag the equipped icon to the hotbar, then activate it to use one unit on success. A depleted type keeps its slot and shortcut until resupplied. Right-click the equipped icon to free its slot.

The hotbar has two rows of ten. The first row defaults to **Q**, **E**, **R**, **F**, **T** and **1** through **5**. The second row uses **Shift** with **1** through **0**. Communications options take priority while open. Editing shows both rows, and assigning any second-row shortcut keeps that row visible in flight. Drag a shortcut to move or swap it. Right-click it while editing to clear it.

Drag each mounted laser to the hotbar. Activate its shortcut to toggle the beam. Both lasers can run together while weapons fire. Each active laser adds its own energy demand to the ship's installed draw. Removing the laser or clearing its last shortcut stops it. Power failure, cloaking, landing, death and loss of control also stop the beams.

The host validates transfers, equipped consumable types and beam toggles. Each player owns their hotbar layout. Reliable selection updates tell the host which abilities and tools have shortcuts. Equipment revisions and item identities guard against a pending toggle activating a replacement tool.

**Responsibilities during Initialization Phase:** Load item categories and definitions, validate their values and gameplay references, and create the session's item store and containers. Create and equip starting items on the host, or establish their synchronized copies on clients. Once equipment is ready, initialize the local hotbar from the saved layout or the ship's selected abilities.

**Responsibilities during GamePlay Phase:** Validate and apply item moves, swaps, and merges while maintaining consistent quantities and locations. Notify equipment and interface systems when contents change. Allow players to assign, rearrange, or clear hotbar shortcuts, and update shortcut availability as the inventory or loadout changes.

### MovementSystem

Use the mouse wheel during flight to zoom in or out. The `[camera]` section of [config.cfg](config/config.cfg) controls the local flight camera. Lower `min_zoom` (default `0.5`) for a wider view or raise `max_zoom` (default `1.0`) for a closer view. Set `default_zoom` (default `0.68`) within those limits, including either endpoint. All three zoom values must be positive and finite. These settings leave the star map unchanged.

The camera eases vertically toward your aim, even while you fly in the opposite direction. With `vertical_look_ahead_percent = 64`, the ship settles 64% of the way down the screen when you aim up and 36% when you aim down. Set this percentage to `50` to disable look-ahead. It must be at least `50` and below `100`.

Increase `vertical_look_ahead_smoothing_seconds` for a slower pan. The default `0.28` covers about 95% of the distance in 1.8 seconds. Values from `0` to `60` are valid. At `0`, the view moves immediately once you hold the new direction for 100 ms.

**Ownership:** Each ship owns its position, rotation, velocity, and movement configuration. Its controlling player supplies movement input. The host determines authoritative movement; clients predict their own ship's movement and display synchronized movement for other players. The local player owns their camera and input settings.

**Responsibility:** Turn steering input into ship movement, including thrust, turning, afterburner, braking, and collision response. Use the ship's equipment-derived movement values and power availability, and keep the displayed motion consistent with the host's results.

**Contribution to gameplay:** Players thrust forward or backward, strafe relative to their ship, and turn toward the mouse cursor while aiming. Hold **Space** while thrusting forward (**W** by default) to use the afterburner. It uses the engine's boosted speed and acceleration at increased energy demand. Hold forward and backward together (**W** + **S** by default) to brake. Press **B** to toggle automatic braking. Ship mass affects turning and braking response. Without an available engine or sufficient power, thrust, turning, and braking stop responding while existing velocity continues to carry the ship. Movement collisions prevent passing through solid surfaces and allow sliding along them.

**Synced: Yes.** The host simulates movement at 60 Hz. Clients send movement commands and the host sends movement snapshots on the 30 Hz network cadence using unreliable messages. Local prediction makes a client's ship respond before the host's reply; authoritative updates correct differences and replay pending input. Other ships are displayed smoothly between received states. Initial state and recovery snapshots use reliable delivery when joining or resynchronizing.

**Responsibilities during Initialization Phase:** Establish each ship's starting position, rotation, and velocity, then configure movement from its equipment, mass, and power state. Connect local input and the following camera to the controlled ship. Joining clients apply the host's initial movement state and prepare local prediction and remote movement presentation. Activate movement synchronization only after session readiness checks succeed.

**Responsibilities during GamePlay Phase:** Read steering and braking input, simulate movement and collisions, and update movement capabilities when equipment or power changes. Exchange commands and host results, correct local prediction, and smooth remote ships. Clear held actions when player control becomes unavailable, and request fresh authoritative state if movement synchronization needs recovery.

### NetworkSynchronisation

**Ownership:** The host owns the authoritative simulation timeline and completed gameplay state. Each session has its own synchronization coordinator. Clients maintain local movement prediction, timing estimates, and presentation of other ships while accepting the host's gameplay results.

**Responsibility:** Keep players' views of the shared world consistent, apply commands to the correct player and ship, and coordinate simulation updates with network publication. Handle the initial state needed to join, ongoing updates, and recovery when movement synchronization falls behind.

**Contribution to gameplay:** Players see the same ships, resource values, equipment-driven capabilities, and supported ability effects. Local movement prediction keeps steering responsive, while smoothing makes other ships move continuously between updates. Equipment transfers, ability activation, resource changes, and movement are processed in a defined order on the host so their effects agree within the shared simulation. Joining players receive the current world state while existing players continue playing.

**Synced: Yes.** The host simulates at 60 Hz and publishes movement at 30 Hz through unreliable messages. Changed gameplay state is sent reliably on the 30 Hz cadence. World membership and ship-control changes, item contents, and action results use reliable delivery; personal inventory and equipment contents go to their owner. Clients reconcile predicted movement with host results and reject outdated or unrelated-session updates. Initial and recovery movement snapshots are delivered reliably.

**Responsibilities during Initialization Phase:** Establish the host's session identity and starting simulation time. Supply joining clients with the ships and control assignments in the world, movement state, gameplay resources and effects, and their item contents. Apply and validate this initial state before activating synchronization. Prepare client timing, prediction history, and remote-ship presentation, then begin normal updates after readiness checks succeed.

**Responsibilities during GamePlay Phase:** Collect and validate player commands, advance the host simulation, and distribute completed results. Adjust client prediction timing for network delay, reconcile local movement, and smooth remote movement. When movement updates stop arriving or local prediction can no longer be reconciled, temporarily suspend prediction and request fresh authoritative movement state. Resume after recovery; a recovery timeout ends the affected client's session. Clear obsolete commands when players leave or their ship assignment changes.

### NetworkSystem

**Ownership:** Each local session owns its network manager and active connection transport. The host controls player admission, membership, and spawn approval. Clients connect to that host and submit gameplay requests for authoritative handling.

**Responsibility:** Establish and maintain multiplayer connections, check compatibility and player capacity, coordinate joining, carry gameplay messages, and handle departures or connection failures.

**Contribution to gameplay:** Players can host or join through Steam lobbies using GodotSteam MultiplayerPeer, or connect directly by IP address and port over LAN using ENet. Sessions support up to ten players including the host. Joining players receive their starting world and player state before gaining control, and session messages announce joins and departures. Compatibility checks prevent players with mismatched gameplay data or configuration from joining the same game.

**Synced: Yes.** Connection setup and readiness are coordinated between the host and clients. Join confirmations, membership changes, initial world state, gameplay updates, item transfers, and ability requests and results use reliable messages. Frequent movement commands and snapshots use unreliable messages. The transport carries synchronized state; its local connection objects are not themselves replicated.

**Responsibilities during Initialization Phase:** Start the selected Steam or LAN transport and establish the lobby or endpoint. Compare game, protocol, configuration, and gameplay-data compatibility, and enforce the player limit. Steam connections also verify lobby membership and the expected host identity. Complete the join exchange, obtain host approval for the player's ship, deliver initial world and player state, and report readiness after confirmation.

**Responsibilities during GamePlay Phase:** Route gameplay requests and updates, accept eligible new players, and monitor connection health. Remove disconnected or timed-out players and their pending requests, then notify remaining players. Losing the host ends a client's session; host migration is not implemented. Closing a session releases the connection and leaves its Steam lobby when applicable.

#### Player identity and reconnects

The host uses the verified Steam ID for a Steam session, including for the hosting player. LAN hosts have a local host account. A remote LAN player gets one random ID on first join, stored in `user://lan_client.id` outside the configuration directory. The file stays in the player's Godot user directory when the game closes.

The LAN client derives a separate credential for each economy world using HMAC-SHA256 with the private client ID and the world's GUID. Only the derived credential goes to the host. The host uses its SHA-256 digest as the account key. Restoring a captured world preserves its economy ID, balances and outstanding station fines. A returning player can reclaim the same account after restarting the client or receiving a different ENet peer ID.

Keep the ID file private. Players who share the same user directory share a LAN identity. Deleting the file creates a new identity on the next LAN join. If an existing file cannot be read or has an invalid format, the join stops so the player can restore the file. A new world grants its own starting balance.

#### World resource replication

Network protocol 46 uses world resource schema 7. Each station row ends with cumulative shield points restored during recovery, or `-1` outside recovery. The reliable packet contains `[version, session, batch, baseline, index, chunks, loot, removed, stations, motion]`. A baseline carries full stacks. Subsequent batches send a full stack for each new or changed item, removed drop IDs for pickups, and a flat array of `[dropId, dropRevision, containerRevision, x, y, driftX, driftY]` groups for motion alone. Clients validate the complete batch and reuse existing items and containers when only the position and drift have changed.

The host batches live ore releases for ready players in a reliable byte array with a 16-byte session ID, a one-byte count and up to 20 pairs of 32-bit coordinates in release order. The host plays its cues immediately. Batches flush on world resource publication, at capacity and before a remote pickup or a new peer becomes ready. Successful pickups `[session, stackCount]` go only to the collector. These events cover drops collected before the next snapshot without replaying earlier sounds to joining players.

### Sessions

**Ownership:** Each running game has a local session coordinator responsible for the session's lifetime. The world owns ships and the shared item store. Each connected player has a player session owning their personal inventory and current ship-control assignment; equipment belongs to the ship.

**Responsibility:** Keep the world, player ownership, gameplay services, and interface connections together for one play session. Coordinate startup and activation, and release acquired resources when the session ends or fails, including when startup only partially completes.

**Contribution to gameplay:** Players act through their assigned ships and retain a separate personal inventory for the current session. A ship can be controlled by at most one player at a time. When a player leaves, their current ship and personal inventory are removed, while the remaining players can continue. Ending the host's session ends the clients' participation as well.

**Synced: Yes.** Participant membership and ship-control assignments are reliably distributed by the host. Personal item contents and ship gameplay state follow their respective synchronization paths. Requests identify the current ship assignment so delayed actions from an earlier assignment cannot affect a new one. Each machine's session lifetime, interface connections, and cleanup remain local.

**Responsibilities during Initialization Phase:** Create the world, item store, gameplay services, network connection, and local player interface. Establish participant inventories and host-approved ship assignments, and track the resources that must be released if startup fails. Activate the session only after network state and local gameplay bindings are ready. Existing session capture and restoration support uses in-memory state; gameplay disk save/load is not implemented.

**Responsibilities during GamePlay Phase:** Maintain participant ownership and current ship assignments, and reconnect controls and equipment views if an assignment changes. Coordinate player departures and session shutdown with the world and network systems. On exit or failure, stop gameplay activity and release the session's connections, objects, and interface bindings so a subsequent session starts independently.

### ShieldSystem

Ships and stations share the same shield rules. Player equipment, enemy definitions and station definitions supply the base values. Temporary effects can modify ship stats. The host controls shield changes and clients receive the confirmed state.

**Responsibility:** Maintain shield charge within its capacity, recharge it when powered, drain it when power is unavailable, and track the recovery delay after depletion. Determine whether shield protection is available from the installed generator, power supply, remaining charge, and recovery state.

**Contribution to gameplay**

A powered shield absorbs damage and restores `ShieldRegenerationPerSecond` points per second. Each point costs `EnergyPerShieldPoint`. Losing power immediately disables protection and drains charge according to `unpowered_drain_percent_per_second`.

When charge reaches zero, regeneration pauses for `DownTime` milliseconds. With an energy surplus at the deadline, free recovery restores `ShieldRecoveryPerSecond` points per second until one full capacity has been restored in total. Further hits do not subtract from this total. A new break restarts downtime. Without a surplus at the deadline, the shield waits for one and resumes at its normal rate. Each rate can be changed independently.

Equipment and temporary abilities can change maximum capacity. Added capacity fills through normal recharge, while a reduced maximum caps the remaining charge. Removing the generator clears shield capacity and charge, so reinstalling it requires recharging. The HUD shows current and maximum shields and dims the shield display when protection is unavailable.

The shield briefly lights up in a clockwise sweep when protection comes online. Direct weapon hits reveal the field and send ripples out from the contact point, including the hit that depletes it. The host includes the target ship index and ship-local hit position in weapon events so ripples follow the ship on each client.

Set `outline_padding_px` in the `[shield]` section of [config.cfg](config/config.cfg) to an integer from 0 to 32. The default is 10 sprite pixels. At startup the game expands the opaque silhouette and merges overlapping regions into a single outline. This setting only affects rendering. Collision geometry and weapon range stay unchanged.

**Synced: Yes.** The host advances shield resources during the 60 Hz gameplay simulation. Changed shield charge, capacity, protection availability, recovery timing and relevant ship stats are included in reliable gameplay updates at 30 Hz. The latest direct shield contact in each update carries a revision and a ship-local point. Clients use it to recover the ripple if a shot is lost, and suppress duplicate contacts from the live shot and reliable update. Joining players receive the current shield state without replaying old hits. Earlier contacts in the same interval, individual tracers and tool pulses can still be lost.

**Responsibilities during Initialization Phase:** Establish each ship's shield resource and derive its capacity, regeneration rate, recovery rate and downtime from equipment and modifiers. Newly initialized ships start with full shields at their initial capacity, although protection still depends on power availability. In-memory session restoration recovers shield charge and recovery timing with the ship's state. Joining clients apply the host's initial shield state before gameplay becomes ready.

**Responsibilities during GamePlay Phase:** Recharge or drain shields according to power availability, enforce depletion downtime, and update protection readiness. Apply capacity changes from equipment and temporary effects without granting an immediate refill. Keep shield values within the current maximum and publish changes through the ship's shared gameplay state so the HUD and other players remain up to date.

### ShipSystem

The world owns ship lifetimes. Player ships own their equipment, cargo and energy state. Every ship has health, shields and active effects, with the host controlling gameplay state.

Ship definitions supply appearance, collision geometry and firing points. Player loadouts supply equipment and modifiers. Enemy ships start from flat combat stats.

**Contribution to gameplay:** Players currently start in a fighter. Equipping an engine, hull, shield generator, reactor, battery, and weapon equipment changes the ship's loadout, with supported equipment values determining movement, power balance, shields, and available abilities. The HUD shows the controlled ship's health, shields, energy, velocity, armor, and mass. Player ships share an allied faction for cooperative ability targeting.

**Synced: Yes.** The host reliably distributes ship creation, removal, and control assignments. Changed resources, effective stats, conditions, and active effects are sent in reliable gameplay snapshots on the 30 Hz network cadence. Movement uses unreliable snapshots at 30 Hz, with local prediction and correction for the controlled ship and smoothing for other ships. Detailed equipment contents are sent reliably to the controlling player; other players receive the resulting ship capabilities. Ship definitions load locally and participate in compatibility checks.

The host constructs ships with their appearance, collision shape, movement and gameplay resources. Player ships also receive equipment containers, inventory and a starting loadout. Clients receive the authoritative state before gameplay becomes ready.

**Responsibilities during GamePlay Phase:** Keep each ship's capabilities consistent with equipment changes, power availability, and temporary effects. Participate in the shared simulation so resource and ability updates feed into movement and synchronized gameplay state. Present the controlled ship and other ships using their respective movement updates. Clear held input when control is lost, and release equipment and runtime state when the world removes the ship, including when its controlling player leaves or the session ends.

### StatSystem

The host calculates effective stats from each ship's base values and active effects. Clients receive the confirmed results.

**Responsibility:** Combine ship modifiers, installed equipment, and supported temporary effects into the values used by movement, energy, shields, and the HUD. These include movement speeds and acceleration, mass, armor, shield capacity and recovery timing, and energy production, consumption, and storage. Keep calculated values non-negative and reject invalid results.

**Contribution to gameplay:** Equipment choices determine the ship's capabilities: engines supply movement values, hulls supply armor, shield generators supply shield values, reactors supply energy production, and batteries supply storage. Ship bonuses apply only when the corresponding equipment is installed, so a movement bonus cannot replace a missing engine. Every installed item's mass contributes to the ship's total mass, affecting turning and braking. Equipment contributes its configured continuous energy demand. Temporary stat effects currently modify shield capacity, combining flat additions before percentage adjustments. The supported Shield Capacity Boost increases the maximum without immediately filling the extra capacity. Armor reduces damage that reaches the hull.

**Synced: Yes.** Effective ship stats and the presence of the relevant equipment are included in reliable host gameplay snapshots when state changes, on the 30 Hz network cadence. Joining clients receive the initial values before gameplay becomes ready. Clients can use another ship's confirmed capabilities without receiving its detailed equipment contents. Shared stat definitions load locally and participate in compatibility checks.

**Responsibilities during Initialization Phase:** Load and validate the stat catalogue and gameplay references, prepare equipment values, and calculate starting capabilities from each ship's definition and installed loadout. Supply resource capacities and movement values before initial resource setup. In-memory restoration rebuilds the ship's effective stats with its saved active effects; joining clients apply the host's confirmed values.

**Responsibilities during GamePlay Phase:** Recalculate affected values when equipment changes or temporary effects are applied or expire. Supply updated movement settings, energy balance, and resource limits to the systems that use them. Removing equipment removes its associated capabilities and contributions, while an expiring shield boost returns capacity to the remaining calculated maximum. Publish resulting changes through the ship's gameplay state for synchronization and HUD updates; EnergySystem and ShieldSystem use these values to advance resource amounts.

### WeaponSystem

By default, **Tab** cycles enemy targets and **Shift+Tab** selects the nearest enemy. Use the left mouse button for primary fire, **V** for secondary fire and **X** to switch weapon systems on or off.

Player ships have two permanent mounts. The first accepts light or medium weapons. The second accepts light weapons, and installing the Heavy Weapon Upgrade enables medium and heavy weapons there too. Removing the upgrade returns an incompatible weapon to cargo as part of the same transaction. The host rejects a change that would lose equipment.

Use the Weapons tab to assign each weapon to primary fire, secondary fire or both. **Attack neutral** and **Attack allied** start unchecked. A protected ship or a selected, protected station under the cursor blocks firing. Changing a checkbox also updates protection against projectiles already in flight. The weapon's own `Targets` and `AffectedTargets` still limit direct and area damage.

Shots pass through unselected stations, even when fired from inside their outlines. Rockets can only lock onto a station you explicitly select. Shells and rockets remember the station selected at launch, even if you switch targets or release the trigger. Explosions can damage nearby stations regardless of selection. By default, only hostile stations take splash damage. Automatic turrets target ships.

Weapons reload when empty or after the trigger has been idle for `idle_reload_delay_ms` in the `[weapons]` section of [config.cfg](config/config.cfg). Turning weapons off stops their passive energy draw and leaves launched projectiles, abilities, consumables and tools alone. Press **X** again after the cooldown to restart with full magazines. The host waits for the longest equipped reload, any remaining firing cooldown and the configured minimum `reactivation_cooldown_ms`.

The host confirms weapon transfers, publishes equipped item state to players, and sends accepted shots for presentation. Scanners display the enemy's built-in weapon, damage source, sustained DPS and ability cooldowns.

At startup the game validates weapon values, damage sources, presentation profiles and mount sizes. During play the host validates transfers against the resulting equipment layout and updates the ship's stats. Emptying a weapon mount clears its local weapon shortcut.

### WorldSystem

Each session owns a world containing ships, player sessions, and a shared item store. The host controls the world and creates enemy drops. Clients maintain synchronized local copies.

**Responsibility:** Track which ships and players exist, create and remove ships, and keep player-control assignments consistent. Provide the shared collection of ships used by gameplay simulation, ability targeting, and synchronization.

**Contribution to gameplay:** Players join the same play space with ships placed at separate starting positions. Their ships share an allied faction so supported cooperative abilities can target teammates. Existing players can continue playing as others join or leave. When a client leaves, their current ship and personal inventory are removed while the remaining players stay in the session.

**Synced: Yes.** The host reliably distributes the current ships and player-control assignments when players join and when those relationships change. Clients create missing ships, update assignments, and remove entities that no longer belong to the world. Movement uses its own 30 Hz synchronization, while ship resources and effects use reliable gameplay snapshots. Personal inventory and equipment contents follow the owner-specific item synchronization path.

**Responsibilities during Initialization Phase:** Create the session's world and item store, validate requested ship types, and establish host-approved ships with their starting positions and player assignments. Apply the session's starting inventory and equipment, initialize ship resources, and connect the local player to their ship. Joining clients reconstruct the host's current world before gameplay becomes ready. Existing in-memory capture and restoration can rebuild world state; player-facing disk save/load is not implemented.

**Responsibilities during GamePlay Phase:** Maintain the ships and player assignments used by the shared simulation and targeting systems. Add newly approved players, publish changes to world membership and control, and remove departing players and their associated state. Preserve ship identity and equipment when internal control assignments change, and clear held input when a ship loses control. Release remaining ships and player state when the session ends.
