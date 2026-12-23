# Game Data Designer

Local browser frontend and Python REST API with an embedded SQLite database for authoring the bundled game data. Everything is served by one Podman container. The game continues to load YAML.

## Start

From the repository root on Windows:

```powershell
.\tools\game_data_designer\start.ps1
```

The launcher uses the installed Podman, starts its existing machine if needed, downloads a pinned official Compose executable into this tool's ignored `.runtime` directory, verifies its SHA-256 checksum, and runs Compose. No Python packages, database services, or Compose executable are installed globally on Windows.

If a Compose provider is already available, the equivalent command is:

```powershell
podman compose -f tools/game_data_designer/compose.yml up --build -d --wait
```

The build installs the Python dependencies inside the image. Startup creates the SQLite database and imports current YAML from `sMPGWM.Game/assets/game_data/entities` and `schemas` only when the database is empty. Each entity document must have its mapped schema. YAML outside these directories is rejected. All imported schemas must declare `Version: "6.0"` and conform to JSON Schema draft-07. Restarting or rebuilding preserves existing edits and export versions.

Open the designer at **http://127.0.0.1:8766/**. Interactive REST documentation remains at **http://127.0.0.1:8766/docs**. Both are bound to the local machine. Frontend assets and the schema validator are bundled locally; the browser needs no CDN or internet access.

After rebuilding the container, reload the browser tab normally. At startup the designer hashes the names and contents of all JavaScript and CSS files, including nested modules. The page loads the current set of assets under that hash. You can keep your browser cache, local drafts and board layout.

## Node browser and creation

An **entity** in this UI is a YAML data file. Select one to show its entries horizontally across the board. Drag the grid or middle-drag to pan, use the mouse wheel over the grid to zoom, or use the toolbar. Fields and relationships scroll inside long nodes; Ctrl+wheel zooms over a node. Keyboard controls on the board are arrow keys to pan, `+`/`-` to zoom, and `0` to reset.

Use **All tiers** to select a tier in any file whose entries have a `Tier` field. **All subtypes** lets you select a hull weight, weapon or turret archetype, or consumable type. Combine both filters to narrow the board and use **Clear filters** to see the whole file again. The designer remembers the selection for each file. Filters include local edits and apply only to the top row. Hidden drafts are still included in **Commit drafts**.

Expand a relationship to show its target below the parent. Products and materials also show **Produced by** links, so a crafting recipe can be followed through required materials and their recipes to resources. Repeated entries share a draft. Cyclic branches stop at a link back to the earlier occurrence.

Choose **Expand** in a node header for a larger editor. Each entry shows its scalar fields before nested objects and lists. Use **Filter fields** to search the current entry by YAML key or field label, including nested fields. For example, open `enemies`, expand `alien_fighter` and type `energy` to see `EnergyRegenerationPerSecond`, `EnergyStorage` and the energy costs. Clearing the filter brings back the full form. **Done** or **Escape** returns to the same board view. Edits stay in the same local draft until you commit or discard them.

**Create entry** opens a schema-driven form. Required fields, enums, numeric bounds, nested values, and variants come from the YAML schemas. References use dropdowns. Submit saves the entry to SQLite immediately but does not export or refresh the board. Hit **Refresh** to fetch it. Settings-only documents, such as universe settings, are edited through their existing node.

## Edit item categories and pickup sprites

Open `items/item_category_definitions` and expand **Materials**. In **Pickup sprite**, select a bundled file or choose **Upload PNG**. The preview shows the effective image. Choose **Commit drafts** to export. The change applies to the whole category and leaves inventory `Icon` fields alone. Products continue to use their existing sprite. **Use default** removes the override from Materials. Change **Default pickup sprite** on the document settings node to replace the inherited crate everywhere.

To add a category, choose **Create entry** in the same document. Set `Id` to `salvage`, `DisplayName` to Salvage, `ItemKind` to `material` and `TabCategoryId` to Crafting. Enter a description, optionally add `CanStack` and choose a sprite. Submit and **Refresh**. In `items/materials`, create `wreck_scrap` and choose Salvage as its `CategoryId`. Refresh and choose **Export current state**. The item category picker lists only categories compatible with that file. A category's kind determines gameplay rules. Recipes must still match the exact category of their primary output. Renaming a category through its node updates references on commit.

Use the optional `DropGroups` list for exceptions. A group can override the category sprite for several members, such as the six ores in Resources. Each member needs an `ItemId` from that category and may specify three `Tint` channels between 0 and 1. List an item only once. The sprite comes from the group first, then the category, then the document default. A group without a sprite can supply tints alone, as in Shards and Stardust. Remove a member's `Tint` or choose **Clear group tints** for original PNG colors. Tinted previews include the highlight correction for the six-tone grayscale art.

Bundled artwork uses `res://assets/world/item_drops/<name>.png`. Uploads are staged under `user://item_drops/designer/<name>.png`. The API also accepts a custom pack name made of ASCII letters, digits, underscores and hyphens. Choose a portable filename without directories. PNGs must be at most 4 MiB and 1024 pixels per axis. If an upload would replace a different staged PNG, the designer gives it a unique suffix. Uploads survive restarts and only referenced files are included in each bundle.

### Install a bundle

1. Close the game and back up any existing local overrides. Use a mod-enabled build with `reload_config_on_start = false` in the packaged `config/config.cfg`. Set the same value in an existing `user://config/config.cfg` so startup keeps your edits.
2. Open the exported `game_data_v6.<minor>` folder. If only pickup artwork changed and the installed items match, copy just `config/items/item_category_definitions.yml` and any `item_drops/` into the corresponding locations under Godot's `user://` directory. This leaves every item file untouched. For item edits, install `config/items/` together to keep catalogue versions consistent. For renames affecting recipes, equipment, enemies or other references, install the entire `config/` folder as well. Keep the pack folder and filename case intact.
3. Restart to load the new YAML and PNGs. Only resources currently spawn as live pickups. Preview the other categories in the designer. Give all peers the same bundle. Multiplayer compatibility checks include category YAML and exclude loose PNG bytes.

## Stat Browser

Choose **Stat Browser** on the toolbar and select a player ship and loadout. **Include drafts** starts enabled and applies local ship, loadout, item, weapon archetype, projectile, damage source and mass class edits over the current board snapshot. Uncheck it to compare with the saved values. Close the dialog to edit the board, then reopen it to see the updated numbers. Use **Refresh** to fetch new entries or changes saved elsewhere.

**Damage per target** shows sustained shield and hull DPS if every shot hits one target. Both include reloads and the damage source multipliers. Hull DPS is shown before armor mitigation. Fixed penetration stays at its configured value even with upgrades or temporary effects. Blast radius comes from the projectile.

The browser shows mass and energy by slot, battery endurance, movement factors, weapon and tool values, and sortable resolved stats. Expand a stat to see each source. Ship `StatModifiers` are part of the base together with the original equipment values. Loadout presets have no upgrades or temporary effects. Missing systems show a dash. Shield downtime uses milliseconds. Reload and pulse times round up to simulation steps.

Armor shows the rating followed by its damage reduction in parentheses. Expand Armor to compare the current reduction with the result of adding 10 points. For example, 15 armor reduces damage by 13.04%, and 25 armor reduces it by 20%.

In `items/hull.yml`, choose `light_hull`, `medium_hull` or `heavy_hull` for `CategoryId`. All three fit the same `hull` slot and share its upgrade options. The ship's movement depends on total mass, so set each hull's `Mass` and `Armor` independently.

When either firing group contains a pair, the preview assumes you use that group. The **Weapons** table shows each weapon’s damage with its set bonus and the pair’s shared rate. Sustained DPS assumes both magazines start full and both weapons wait for each reload. When both reload together, only the longer delay counts. For unequal magazine sizes with two long reloads, the estimate averages these delays over a full cycle and ignores fractional tick rounding between reloads.

Energy scenarios estimate all equipped weapons firing at their displayed rates or all tools active. The shield generator’s **Active** column shows its additional draw during normal regeneration. During recovery, firing uses the same energy as firing with full shields. Add any simultaneous tool costs when checking peak demand. Battery times use the full capacity and average energy flow. They do not predict whether the battery can cover each individual shot.

Compare the two tier 1 shield generators in the Stat Browser. The `starter` loadout’s Electromagnetic Deflector grants Shield Recharge and restores 8 points per second during recovery. The `development` loadout’s Shield Blocker Mk1 grants Shield Block and restores 10 points per second during recovery. Both generators have the same mass and passive draw. Holding Shield Block drains 25 energy per second from the battery even when the ship is idle.

The starter reactor produces 240 energy per second and the loadout draws 230 while idle. The Electromagnetic Deflector spends 4 energy per second during normal regeneration, leaving 6 per second for the battery. Free recovery leaves the full 10 per second available. Check the energy scenarios after changing equipment or rates.

## Configure engine energy use

Select **items/engine**. The editor, **Create entry** and **Create from this entry** show `AfterBurnerEnergyConsumption` directly below `EnergyConsumption`. Set it to the extra energy per second while boosting. The Ion Thruster draws 16 per second and another 4 while boosting, for a total of 20. The Stat Browser shows these costs in the engine’s **Passive** and **Active** columns.

## Configure ship shields

Open `items/shield_generator` for player shields. `EnergyConsumption` is the generator's fixed draw. Set `ShieldRegenerationPerSecond` to the normal rate in points per second. During normal regeneration, each point restored costs an additional `EnergyPerShieldPoint`. Set this cost to zero for free normal regeneration. A full shield draws only the fixed amount.

After full depletion, regeneration stops for `DownTime` milliseconds. When downtime ends, the ship qualifies for recovery only if current energy production **exceeds** continuous demand before shield regeneration. Individual shots spend energy when fired, so their average draw in the browser does not count toward this check. A zero or negative balance keeps the shield at zero and forfeits recovery for that cycle. Once the balance turns positive, normal regeneration resumes at the configured cost.

Set `ShieldRecoveryPerSecond` to the total points restored each second during recovery for **no additional energy**. The generator still draws its fixed amount. Both rates must be positive. Bundled generators start with recovery at twice the normal rate. For example, the Electromagnetic Deflector restores 4 points per second normally and 8 during recovery. You can edit either rate independently.

The surplus is required only to start recovery. The browser’s recovery scenarios show the cost while recovery is running. Recovery ends once the total points restored equal the current maximum shield capacity. Further hits do not subtract from this total. If the shield still needs points, normal regeneration resumes.

An empty battery disables weapons and shields. Any positive charge restores power. Shots still require their full energy cost and shield downtime still applies. While unpowered, the shield loses a percentage of maximum capacity each second. Set `unpowered_drain_percent_per_second` under `[shield]` in `config.cfg` to change the default of 100%.

Only shield generators offer these upgrades. The cyan-white shard adds 1 or 2 points per second. Purple stardust increases regeneration by 3% or 5%. Yellow stardust cuts the energy cost per point by 3% or 5%.

## Configure mass classes

Open `mass_classes` to edit the ordered list. Give each entry a unique `Id`. Start the first `MinMass` at zero and increase it for every subsequent entry. The game adds the ship’s mass and all equipped items, then selects the last class whose `MinMass` is at or below that total. Cargo adds no mass.

The bundled thresholds are `very_light` at 0, `light` at 460, `medium` at 500, `heavy` at 540 and `very_heavy` at 580. In the Stat Browser, `fighter_m` has 232 base mass. The `starter` preset weighs 545 and falls in `heavy`. The `development` preset weighs 517 and falls in `medium`.

To check the balance of `fighter_m`, equip the same tier of engine, shield generator, reactor, battery, radar scanner, tool fixture, mining laser and repairing laser. Fill both weapon mounts and match the hull, weapons and any modules to that tier. The ranges below cover every allowed weapon pair. Light weapons weigh 3, medium weapons weigh 5 and heavy weapons weigh 7 at every tier.

| Hull | High-tech modules | Tiers 1–4 | Tier 5 |
| --- | --- | --- | --- |
| Light | None | `light` (486–496) | `very_light` (453–455) |
| Medium | None | `medium` (526–536) | `light` (493–495) |
| Heavy | None | `heavy` (566–576) | `medium` (533–535) |
| Heavy | Armor Reinforcement + Heavy Weapon Upgrade | `very_heavy` (606–620) | `heavy` (573–579) |

The two high-tech modules together add 40 mass at every tier. Removing the scanner and both tools while keeping the tool fixture preserves the classes shown above.

Set each factor above zero and at most one. `RotationFactor` scales turning speed. `AccelerationFactor` scales normal and afterburner acceleration. `BrakingFactor` scales the full braking rate, including speed-dependent drag. Both top speeds stay unchanged.

The **Movement** table shows the active class, the next threshold, and the effective values after applying class factors. The braking example uses the normal top speed. **Resolved stats** shows the values before class factors.

## Configure world resources

Open `worlds/asteroids/asteroid_fields` to edit the shared **Generation** settings alongside `in_system` and `open_space`. Each field needs distinct families including `plain`. Set the open-space extent scale above the in-system value. In `worlds/asteroids/asteroid_types`, the plain asteroid has a fixed null resource and zero resource amount. Choose a resource from `items/resources` for every other type.

Define `GameType` on each entry in `worlds/celestial_definitions`. Multiple definitions can share a type. In `worlds/celestial_resources`, each type can have one optional list of resources. The picker lists each type once and the graph links to every matching definition. Renaming a type on all its definitions in one commit updates the resource list and required planets. Changing only some definitions leaves the original type's references in place.

In `worlds/universe`, each `RequiredPlanets` choice needs a guaranteed system and an eligible planet that fits that system in every universe size.

## Configure ship and station presentations

Open `ship_presentations` to edit the ship texture, optional explosion, tool and weapon fixture points, and collider. Choose `generated` to derive a collider from the texture or `provided` to supply a polygon in `ColliderPoints`.

Set `EngineMode` and choose looping clips from `sound_effects`. Enable forward looping in the Godot import settings for each engine WAV.

- Use `simple` for agents. Set only `EngineCruisingId` for the engine sound. The `alien_fighter` plays `engine_d_med` and fires its thrusters while moving.
- Use `complex` for players. Set `EngineIdleId`, `EngineAcceleratingId`, `EngineCruisingId` and `EngineAfterburnerId`. The `fighter_m` uses Engine C's low, high, med and max clips, respectively.

Add a `Thrusters` entry for each nozzle. Use inclusive pixel coordinates measured from the top left of the texture, starting at zero. The two nozzles on `alien_fighter` span `[[8, 23], [8, 31]]` and `[[8, 32], [8, 40]]`. Ordering the endpoints from top to bottom directs exhaust to the left. The span sets the width of the flame and particle spray.

For optional reverse jets, add top-to-bottom spans under `ReverseThrusters`. The jets point toward the nose and render beneath the hull sprite.

Use left-to-right spans under `North` and `South` for the two optional lateral groups. Put shared nozzles in `YawThrusters` and strafe-only nozzles in `SideThrusters`. Define each nozzle once. Strafing right fires both north groups and strafing left fires both south groups. Turning alone or during forward thrust fires north yaw for counterclockwise turns and south yaw for clockwise turns. Strafing or reversing takes priority over turning. These small jets reach about 12 pixels.

Select the presentation's `Id` in the top-level `PresentationId` picker in `ship_definitions` or `enemies`. Multiple ships and enemies can share a presentation. Each keeps its own gameplay stats. The enemy's separate `Weapon.PresentationId` selects its weapon effects.

Open `space_station_presentations` to configure the texture, docking hub points, collider and optional explosion. Choose a `PresentationId` in `space_station_definitions` for each station. Stations can share a presentation while keeping their own icons, stats, recipes and upgrades.

## Arm a station or ship

Open `space_station_definitions` and select `pirate_station_t2` for a working example. Its presentation omits `HubPoints`, so pilots cannot request landing permission. Docking hubs, turret mounts and spawners are independent.

1. In `space_station_presentations` or `ship_presentations`, add `TurretPoints` as offsets from the sprite center. To convert a zero-based pixel index to its center, add 0.5 and subtract half the texture size on each axis. Pixel `[112, 110]` on a 256×256 station becomes `[-15.5, -17.5]`.
2. In `turret_presentations`, set the sprite, the rotation `Pivot` measured from the top left texture edge and the `MuzzlePoints` relative to the pivot when facing right. Shots alternate between the listed muzzle points.
3. In `items/turrets`, choose the sprite via `TurretPresentationId` and the firing effects via `PresentationId`. The current turrets are energy-powered hitscan weapons. They target hostile ships automatically.
4. Assign one `TurretIds` entry per mount in the station or player ship definition, in point order. You can repeat an item. Enemies define their own [inline turrets](#configure-enemies). Omit the list or leave it empty to keep all mounts unarmed.

Stations start with full `EnergyStorage`. Set `EnergyRegenerationPerSecond` to the net energy gained each second. Stations have no passive draw, including from mounted turrets. Each shot costs the turret’s `Supply.EnergyPerShot`. Configure [shield settings](#configure-ship-shields) directly on the station. Normal regeneration costs `EnergyPerShieldPoint` per point. After downtime, recovery uses `ShieldRecoveryPerSecond` and costs no energy.

For example, `pirate_station_t2` stores 100 energy and gains 60 per second. Its four laser turrets each fire five shots per second at two energy per shot, spending 40 per second together. Normal regeneration restores 10 points per second at one energy per point. That leaves 10 energy per second while firing and regenerating, or 20 while firing during recovery.

## Configure station spawning

Create a definition in `spawning_definition.yml` and select its `Id` in the station's optional `SpawningDefinitionId` field. Omit the field to disable spawning. Stations can share a definition. Each station tracks its own timers and live ships, and each ship joins the station's faction.

Add one entry to `Spawnings` for each group of enemies.

- Give each entry a unique `SpawningId` within the definition. Choose the enemy and tier with `ShipId`.
- Set `Count` to the number of ships to launch every `IntervalMs` milliseconds of active time. The first launch waits one interval.
- Set the entry's `MaxSpawned` to its live ship limit. It must be at least `Count`. Ships with the same positive `SquadId` at a station share sightings and squad support across waves. Set `SquadId` to 0 for independent ships. Use `Radius` for the scatter distance beyond the station and ship hulls.

The definition's `MaxSpawned` limits the total number of live ships from one station. It must be at least the number of entries in `Spawnings` and can be lower than the sum of their individual limits. Each launch fills only the available slots.

For example, `pirate_t1` launches three Tier 1 fighters every 15 seconds, up to six live fighters. In `pirate_t2`, the fighter, frigate and destroyer entries have independent launch intervals. To change the frigate tier for all stations using that definition, select another `ShipId` under `pirate_frigates` and choose **Commit drafts**.

## Configure explosions and sounds

Select an `ExplosionId` in a ship or station presentation. The bundled ships use `explosion_red` and stations use `explosion_big`. Omit the field to disable the explosion.

In `explosion_definitions`, set the sprite sheet's `TexturePath`, grid dimensions (`Columns` and `Rows`), `FrameCount`, `FramesPerSecond` and `Scale`. Pick a `SoundId` to play audio at the explosion position, or omit it for a silent animation.

In `sound_effects`, give each sound a unique `Id` and add one or more distinct Godot `res://` audio resources to `SoundPaths`. The game loads the clips at startup and avoids playing the same clip twice in a row when there are alternatives. For a single clip, use `PitchScales` to vary its pitch, as in the SMG's `[0.96, 1, 1.04]`. A scale of 1 keeps the recording's original pitch.

Edit the `ShipSounds` node in the same document to choose `ShieldDownId`, `ShieldRechargeId`, `ShieldUpId` and `WeaponSystemToggleId`. Recharge plays during shield downtime. Activating and deactivating the weapon system use the same sound.

Set `LandingId` and `TakeOffId` in `ShipSounds` to one-shot clips shared by all ships.

Set `DronesId` in `ShipSounds` to the sound group shared by all drones. The game repeats clips from the group while a swarm is active and in audible range.

Set `KitsId` in `ShipSounds` to the sound group shared by all kits. Each audible kit use plays the next clip in `SoundPaths` order, starting over after the last clip.

Set `ItemPickupId` in `ShipSounds` for the player who collects a dropped item. Set `MiningBreakLooseId` for the sound nearby players hear when an asteroid releases loot. Each group picks a random clip from `SoundPaths` and skips the previous clip when more than one is available.

Set `DisruptiveExplosionCastId` and `DisruptiveExplosionBlastId` in `ShipSounds` to choose separate sounds for the orb's launch and detonation. The launch uses the Abilities bus and the blast uses the Explosions bus.

Set `PurgeCastId` in `ShipSounds` to choose the sound group for Purge. Audible casts cycle through `SoundPaths` in order at the target's position.

## Configure weapon and tool presentations

Open `weapon_presentations` to edit the effects shared by weapons, enemies and tools. To change only one item, click **+** on an existing presentation to copy it, then give it a unique `Id` within its collection. You can also use **Create entry** and select a collection to start from scratch. Use Godot `res://` paths. The designer validates the path format and the game loads the referenced resources at startup.

After creating a presentation, click **Refresh**. The `PresentationId` picker on a light, medium or heavy weapon, a turret or an enemy's `Weapon` lists weapon presentations. Mining and repairing lasers list tool presentations. Expand the relationship to edit the linked presentation.

### WeaponPresentations

Choose `FireSoundId`, `MetalImpactSoundId` and `ShieldImpactSoundId` for every profile. Use the same ID in both impact fields to play the same sound on metal and shields. The rocket uses `explosion_impact_rocket` for both and a silent `explosion_cremation` animation.

Set `Muzzle` and either `Impact` or `ImpactExplosionId`. Choose **Hitscan** to configure `Tracer` and set `TracerDurationMs` to the travel time in whole milliseconds. Choose **Projectile** to configure the projectile sprite. Muzzle and impact animations play once. Tracers and projectiles loop during travel.

Each sprite uses the same fields. Set `TexturePath` to the sprite sheet. To use only part of the image, add `Region` as `[x, y, width, height]` in pixels from the top left. Divide the selected area into equal cells with `Columns` and `Rows`. Set `FrameCount` to the number of occupied cells in reading order, left to right and then down. Set `FramesPerSecond` for playback speed and `Offset` to shift the centered image by `[x, y]` pixels in local sprite coordinates.

For example, the `heavy_canon_standard` projectile sheet measures 352×32 pixels. With 11 columns, one row and 11 frames, the game displays one 32×32 cell at a time. An offset of `[-5, 0]` aligns the bright center with the firing point.

Use **Add field** to assign `MuzzleShaderPath`, `TracerShaderPath`, `ProjectileShaderPath` or `ImpactShaderPath`. The matching `MuzzleCapacity`, `TracerCapacity`, `ProjectileCapacity` and `ImpactCapacity` limit simultaneous effects in each pool.

For glowing shots, set `TracerShaderPath` or `ProjectileShaderPath` to `res://assets/shaders/tracer_glow.gdshader`. Inside the corresponding sprite, choose `GlowStyle` to match the weapon. Use `Energy` (the default) for a halo tinted by the artwork, `Bullet` for a thin amber streak or `Shell` for a hot nose and a widening orange wake. Leave room for the wake in each shell frame.

The designer reads schemas when it initializes a database. If you see the old scene fields, use a fresh database seeded from the current game files. To keep an existing Compose database, stop its service and start the designer under a new project name with `podman compose -p smpgwm-sprites -f tools/game_data_designer/compose.yml up --build -d --wait`.

### ToolPresentations

Set `BeamScenePath` and `BeamShaderPath` for mining and repairing lasers. Enter `MiningColor` and `RepairingColor` as red, green and blue values from 0 to 1. Add `PulseSoundId` to play a sound with each pulse. Set `MiningLoopSoundId` to a looping sound for a continuous hum while mining.

## Choose direct and area targets

Use the `Targets` checkboxes on an ability, drone, weapon, tool or enemy's inline `Weapon`. Choose one or more categories from the caster's perspective. `Self` means the caster, `Allied` means another allied ship, `Neutral` covers neutral contacts and `Enemy` covers hostiles. Mining lasers use `[Neutral]` for asteroids. Kits automatically target the user and omit both targeting fields.

For an area effect, use **Add field** to add `AffectedTargets` and choose the categories that can be affected around the impact or effect centre. Set this field independently on each area ability, each drone granting one and each weapon whose projectile has a positive `BlastRadius`. This includes delayed explosions triggered by a behaviour. Omit the field for single-target effects.

```yaml
Targets: [Enemy]
AffectedTargets: [Enemy, Neutral]
```

This example allows an enemy as the direct target and includes neutral ships in the blast. Use `AffectedTargets: []` for no collateral targets. For a point-based area, leave all `Targets` unchecked (`[]`) and select at least one category in `AffectedTargets`.

The `TargetingId` profile defines the target kind (`Ship`, `Point` or `Area`), life state, range or radius and mechanical requirement. Use a ship or point profile on the ability and an area profile on a `CreateArea`, `DeployOrb` or `SearchArea` effect. Cloak, shield block and teleport require `Targets: [Self]`. Revive requires an eligible wreck other than the caster.

A projectile uses the launching weapon, ability or drone's categories to choose its direct hit and surrounding recipients. Its impact abilities run on those recipients, subject to life state, mechanical requirements and immunity. A delayed charge always affects its living carrier once and uses its own `AffectedTargets` for nearby ships. Both keep the original caster and faction even if the ship changes allegiance.

## Author abilities

In `ability_definitions`, set `Icon` for the action that turns a toggle ability on and `ActiveIcon` for the action that turns it off. For example, `cloak` shows `ActiveIcon` while the ship is cloaked. Use **Add field** if `ActiveIcon` is missing, or omit it to keep the same hotbar icon in both states.

Mining and repair lasers take `ActiveIcon` directly on the item. The hotbar keeps the green tint while the tool is active.

Define an ability's targeting, effect, blockers and icon once. Grant it through an `Abilities` entry on each equipment item, runtime, consumable, enemy or projectile. Set `CooldownMs` in milliseconds and use `Costs: []` for free activation. For example, the following item in `items/consumable.yml` reuses the repair effect.

```yaml
- Id: rapid_repair_drone
  DisplayName: Rapid Repair Drone
  CategoryId: drone
  EffectColor: [0.18, 1, 0.42]
  Targets: [Self, Allied, Neutral, Enemy]
  Description: "Spend 10 energy to restore up to 35 health to any living ship in range."
  StackLimit: 20
  Mass: 1
  Abilities:
  - AbilityId: raiseHealth
    CooldownMs: 1500
    Costs:
    - StatId: energy_storage
      Amount: 10
```

The `consumable` tab contains the `drone` and `kit` categories. Each item grants exactly one ability with a positive cooldown. A new item ID gets its own timer, shared by every stack of that type. Equipping the type uses one tool fixture position.

Set `EffectColor` on every consumable using red, green and blue values from 0 to 1. It tints the rising particles on kits and the lights and laser beams on drones.

A drone's categories override the shared ability's categories. Range, visibility, life state and `MechanicalOnly` still apply. For example, a salvage drone can revive an enemy wreck when its `Targets` includes `Enemy`. A kit using `raiseHealth` repairs only the user. Other sources keep the ability's own categories.

Consumables require a ship target. They cannot place areas, teleport or cloak. A kit cannot target a wreck, aim a projectile or trigger an area effect.

Open `effect_definitions` or expand an ability’s `EffectId` link to edit its effect. Choose **Kind** at the top of the node or creation form to see its settings. Switching kinds keeps compatible values, drops fields that no longer apply and fills new required fields from the schema. **Create from this entry** copies the current values, including local edits. Give the copy a unique `Id`.

Only a shield generator can grant `ShieldBlock`. Use `Activation: Hold`, zero cooldown and an empty cost list. Holding the shield drains `EnergyPerSec` (default 25), pauses battery charging and prevents firing weapons or using other abilities. `Reduction` is the fraction of damage blocked (default 0.7 for 70%). `AccelerationFactor` scales normal thrust, afterburner thrust and braking. `RotationFactor` scales turn speed. The default of 0.5 halves each rate without changing current velocity or top speed. Reduction and both factors must be greater than 0 and at most 1.

For a reusable skill, create an item in `items/psionic_runtime.yml` with category `psionic_runtime`, one skill, a positive cooldown and a positive energy cost. This category has its own `runtimes` inventory tab and cannot stack. Set `RuntimeSlots.Count` on equipment to 1–3 and `RuntimeSlots.CategoryId` to `psionic_runtime`. The bundled `psionic_amplifier` has three positions. A loadout equipment entry can use `RuntimeIds: [null, psionic_runtime_infection, null]` to preinstall Infection in the second position. Use **Empty slot** to keep an unused position. Duplicate skills are invalid even when runtime IDs differ. Select the skill using the equipment slot key in `SelectedAbilities`.

Purge uses `Selector.FromPsionicRuntime` to remove only behaviours triggered by a psionic runtime. Orbs, areas, projectiles and behaviour hooks inherit the source of the cast. This works automatically for new runtimes. If a ship has Infection stacks from a runtime and a rocket launcher, Purge leaves the launcher stacks intact. `AllowEmpty` lets the cast spend energy and start its cooldown even when nothing matches. To change eligible ships, edit only the `Targets` list for `purge` in `ability_definitions.yml`.

In `projectile_definitions`, set `Speed` in units per second and `MaxLifetimeMs` in milliseconds on each projectile. Set `Collision` to `FirstTargetShipOrWorld` and `ExpireWithoutImpact` to `Discard`. Add `Guidance` for homing projectiles. Omit `BlastRadius` for direct contact.

A projectile's abilities use the impact geometry and must target living ships. Each accepted ability charges the firing ship once per impact. Set damage, damage source, presentation and reload on the weapon. To fire a projectile from a skill, use a `LaunchProjectile` effect with `ProjectileId` and `PresentationId`. Avoid chains that lead back to the same ability, including behaviour hooks.

Choose a `DamageSource` for each weapon and a `DamageSourceId` for each damage effect. Both reference `damage_sources.yml`. A source applies the same `ShieldDamageMultiplier`, `HullDamageMultiplier` and `ArmorPenetrationPercent` regardless of delivery type. Both multipliers must be positive. Penetration specifies the percentage of armor ignored, from 0 to 100. Set `AllowArmorPenetrationModifiers` to `false` to keep that percentage fixed even with upgrades or temporary effects.

For example, Hercules cannons use `armor_piercing` and rocket launchers use `explosive`. To make an armor-piercing rocket, change the launcher's `DamageSource` to `armor_piercing`. The rocket keeps its guidance and blast radius.

For a remotely detonated orb, choose a `Point` targeting profile with a positive `MaxRange`, set `Targets: []` and list the categories in `AffectedTargets`. The `DeployOrb` effect needs an `Area` profile, a timed `BehaviourId`, `Speed` in world units per second and `DurationMs` from launch. The orb passes through obstacles and waits at the selected point. Reactivating the skill or reaching the time limit detonates it at its current position and starts the source's cooldown. See `disruptiveExplosion` in the ability and effect definitions.

For a temporary cloud, choose a `Point` targeting profile with a positive `MaxRange`. A `CreateArea` effect selects a radius profile, `DurationMs` and a behaviour with an `UntilRemoved` lifetime. Its `FadeOutMs` starts after the last contributing area ends.

### Configure buff and debuff stacks

The game groups repeated applications by effect definition and source category on each ship. Runtimes, equipment, consumables and weapons each get their own HUD icon and stack count. Two rocket launchers share the weapon category. A projectile fired by a runtime keeps the runtime category.

Set `StackingPolicy` on the ability in `ability_definitions.yml` to control how repeats work within each group. Infection uses this policy.

```yaml
StackingPolicy:
  Mode: IndependentStacks
  MaxStacks: 5
```

Omit the policy to use independent stacks with a limit of 64. If you include the policy, choose a `Mode`.

| Mode | On a repeated application | Example |
| --- | --- | --- |
| `IndependentStacks` | Each stack expires separately. At the limit, a new stack replaces the oldest in the group. | Infection |
| `RefreshDuration` | Reset the timer on the existing effect. | Disrupt |
| `Discard` | Keep the existing effect and ignore the repeat. | Overheating |

Only `IndependentStacks` accepts `MaxStacks`, an optional limit of 1 to 64 per group. The designer removes it when you switch modes.

In `behaviour_definitions.yml`, set a modifier's `MaxPerTarget` to a positive number to cap its combined contribution across all source categories. Infection sets this limit to `0.25` for normal speed, afterburner speed and energy production. Its `PeriodicAccumulator.MaxPerTarget` of `0.2` limits the maximum health penalty to 20%.

For example, three runtime stacks and three weapon stacks together reduce speed by 25%. Purge removes the runtime stacks, leaving the three weapon stacks with their original timers and a 15% speed penalty.

## Configure enemies

Open `enemies` to edit a ship or create a new enemy. Use a unique `Name` across enemies and player ships. Enemies have no equipment. Set health, armor, movement and shield values directly. Enter total `Mass` including mounted turrets for the mass class that controls turning, acceleration and braking.

Set `Tier` to an integer from 1 to 5. Tier 1 has no icon. Tiers 2 through 4 show increasing ranks, and tier 5 shows a laurel crown. The scanner shows the selected enemy's rank. A smaller icon stays at the lower left of its targeting brackets even when unselected.

Set stats separately for each enemy. The `ShipId` picker in a spawning definition shows each enemy's `Tier` and `Name`. Selecting a different enemy also selects its stats, weapon and drops. The bundled fighters, frigates and destroyers each have five variants.

Set `engage_range` and `retreat_range` in pixels on each enemy. The first distance controls detection and the second controls tracking of the current target. Use positive values with `retreat_range` greater than `engage_range`. Each enemy picks the closest player its squad detects. It keeps that target until the squad loses sight of the player or a different visible player damages the ship. Set `Weapon.Range` independently. The ship starts braking to stop at 75% of that range, accounting for its stopping distance.

The starter Vulcan reaches 1,000 px. Fighters fire at 750 px, frigates at 1,000 px and destroyers at 1,375 px. All three detect approaching players before their primary weapons can fire.

Enable `BrakeRelativeToTarget` to delay braking when a target is flying away. Only the bundled alien fighters use it. At each tier their top speed is 35 px/s above the player's cruise speed and 40 px/s below afterburner speed with a standard engine of the same tier. Equipment upgrades can change that gap.

The `enemyStandby` condition keeps shields lowered and automatic turrets idle on patrol and during the reaction delay. Configure the reaction and aiming delays in the `[enemies]` section of `config.cfg`. Its `damage_alert_ms` setting gives the latest visible attacker a temporary exception to both distance limits after dealing hull or shield damage. Set it to zero to disable the exception. Weapon ranges still apply.

Use the [ship shield settings](#configure-ship-shields) directly on the enemy. Set `ShieldCapacity`, `ShieldRegenerationPerSecond`, `ShieldRecoveryPerSecond`, `EnergyPerShieldPoint` and `DownTime` to zero for an unshielded ship. Set `Mechanical` on ships and enemies for mechanical-only abilities.

Enemies start with full `EnergyStorage`, which abilities can drain. Set `EnergyRegenerationPerSecond` to the net energy gained each second before shots and normal shield regeneration. Include the primary weapon and every turret when budgeting for sustained fire. For example, `alien_fighter` can fire 15 shots per second at 2 energy each. Normal regeneration restores 3 shield points per second at 1 energy each. Sustaining both requires 33 energy per second. During recovery the shield restores 6 points per second for free, so sustained fire requires 30 energy per second. The bundled fighter gains only 7 energy per second and will exhaust its battery under sustained fire.

To arm enemy mounts, add one entry to `Turrets` per `TurretPoints` location in order. Choose `TurretPresentationId` for the sprite, `PresentationId` for a hitscan effect with a tracer and `DamageSource` for the damage profile. Enter `Damage`, `AttackSpeed` in shots per second, `Range` in pixels and `EnergyPerShot` on each turret. Turrets fire automatically.

Each enemy has one inline `Weapon`. Choose its presentation, damage source and firing rate in shots per second. Set `Range` for the distance at which the agent may fire. For `Projectile` delivery, select a `ProjectileId` such as `heavy_canon_standard` on the frigate or `standard_rocket` on the destroyer. Add `AffectedTargets` only for projectiles with a blast radius. Set `SupplyMode` separately.

- **Energy** fires without reloading. The bundled `alien_fighter` uses this mode for its laser. Switching to Energy removes the magazine fields.
- **Ammunition** requires a positive integer `AmmoCapacity` and a positive `ReloadDuration` in milliseconds. Switching to Ammunition starts with 60 rounds and a 1,500 ms reload.

Use self or squad support abilities in the enemy's `Abilities` list. Each ability may appear once per enemy. For example, `{AbilityId: shieldCapacityBoost, CooldownMs: 30000, Costs: []}` allows one free boost every 30 seconds.

Add a resource and quantity to `Drops` for each stackable resource type the ship should leave on death. Use each resource once. The game splits quantities by stack limit, with up to 16,384 total stacks. Leave the list empty for no loot. Player ships and their equipment presets remain in `ship_definitions` and `loadouts/loadouts`.

## Configure crafting outputs

Set `Output` and its matching `CategoryId` in `crafting/crafting_recipe_definitions`. For a recipe that produces more than one item, use **Add field** to add `AdditionalOutputs`. Enter a distinct `ItemId` and a positive `Quantity` for each output. Keep outputs separate from `RequiredComponents`.

The refinery's `water_electrolysis_recipe` consumes one water and produces one hydrogen and one oxygen. Both items link back to electrolysis under **Produced by**. Players must select a multi-output recipe directly. Automatic crafting uses single-output recipes, avoiding a loop between electrolysis and water synthesis.

## Choose loadout equipment

In `loadouts/loadouts`, add an `Equipment` row and choose an unused `Slot`. The dropdown shows the equipment category and the slot key saved in the loadout. `ItemId` lists compatible items by tier, then name. Changing the slot keeps an item that still fits and clears an incompatible item along with its installed runtimes.

All hull sizes fit `hull`. The first weapon mount accepts light and medium weapons. The second accepts light weapons and also allows medium and heavy weapons when either high-tech slot holds a heavy weapon upgrade.

Use the `PrimaryWeapons` and `SecondaryWeapons` checkboxes to assign each equipped weapon to either group, both or neither. Removing a weapon clears its assignments. Moving it to another compatible mount keeps them. A group can be empty.

Only light and medium weapons with matching `Archetype` values can share a group. The two weapons can have different tiers. Replacing a weapon with an incompatible one removes the changed slot from the pair. Assign heavy weapons to a group of their own.

Open `weapon_archetypes` to adjust `SetBonusPercent` for each archetype. A value of 10 adds 10% to each weapon’s damage when the pair fires. Both weapons fire together at the slower attack speed and wait until both are ready. Assigning the pair to both groups grants the bonus once.

## Configure equipment upgrades

1. In `space_station_definitions`, expand a station's `UpgradeEquipmentCategoryIds` list and add the equipment categories it can upgrade. The Armory uses `weapon`, which includes all weapon item categories linked to it by `EquipmentCategoryId`. Every station needs this list. Leave it empty to disable upgrading. Crafting recipes are configured separately.
2. Set the equipment item's `Tier`. Its entry in `equipment_tier_definitions` controls how many shards and stardust items fit. With the bundled values, tier 2 has one shard slot and tier 3 adds one stardust slot.
3. Configure each ingredient's `OfferedModifierIds`. Shards offer `Flat` modifiers and stardust offers `Increased` modifiers. The game filters the pool to the equipment's own stats and its equipment category's `AdditionalModifierIds`.
4. In `loadouts/starting_inventories`, choose an ingredient as the `ItemId`. Add the optional `QualityId` to choose a shard or stardust quality from the matching list. Omit it to use the first quality in that list. When switching ingredient families, choose a matching quality or remove the field.

Each ingredient quality defines groups of modifier slots. Each group's `Tier` selects a value from the modifier's `TierValues`, starting at 1. Its `Slots` sets how many selections use that tier. Players can repeat a modifier and must fill the selected ingredients' slots before applying the upgrade. For example, a jagged Pale-Cyan Shard can add two tier 1 damage bonuses to a Laser Mk2 at the Armory.

## Drafts, refresh, and commit

Inline edits become browser-local drafts. Changing entity selection or collapsing nodes keeps them. Drafts survive closing/reopening the browser, have no automatic expiry, and are scoped to this database's identity. Clearing browser site storage deletes local drafts. No UI entry deletion is provided.

**Refresh** keeps expanded branches, pan, zoom, and drafts. Missing saved entries disappear from the graph; any draft for a missing entry remains in the Drafts dialog for inspection/discard. A saved entry that changed since drafting creates a conflict. The dialog shows the original, draft, and current saved values; choose **Keep my draft** or **Use current saved entry** for that whole entry before committing.

**Commit drafts** saves every pending draft together and creates one minor-version export. Invalid drafts or unresolved conflicts block committing. Every saved-data change advances a dataset revision. If another operation changed the database since the board loaded, the backend rejects the entire commit with **Stale data found — hit Refresh!** Nothing is partially saved, and drafts stay in the browser. Locally known stale boards show this message and disable Commit until refreshed. New drafts may still be edited while stale.

Commit publishes a complete export before atomically applying its candidate data and revision. Failed pre-publication exports leave authored data unchanged. A process interruption after publication leaves a durable pending operation that startup verifies and completes. An ambiguous failed response retains browser drafts; Refresh reconciles them against saved data. When several browser tabs are open, successful commits clear only the submitted draft values, preserving drafts added or changed by another tab.

## Restore a fallback

Choose **Restore export**, select a `game_data_v6.<minor>` folder, and confirm replacement of the currently saved data. Restore validates the complete file set, current schemas, identifiers, and references before making changes. Known exports are also checked against their recorded hashes. Invalid or incomplete folders leave the database untouched.

Restore replaces authored data and advances the dataset revision. It does not create an export or rewind export history. For example, restoring `6.1` after exporting `6.2` means the next commit exports `6.3`. Browser drafts remain local. Refresh afterward to load restored entries and resolve any conflicts. Export folders must use the current schema format.

To use a copied backup, place its complete version folder under `tools/game_data_designer/exports`. It appears in the restore picker even if this database has no export-history record for it. Restoring a copied higher version establishes a version floor so subsequent exports advance beyond it. This restores game data, not the database's internal record IDs or local browser drafts.

## Storage

| Location | Purpose |
| --- | --- |
| Podman named volume `designer-data-v20` (prefixed by the Compose project) | SQLite database at `/data/designer-6.0.sqlite3` with format marker `20` and a separate table of staged PNG bytes |
| `sMPGWM.Game/assets/game_data` → `/seed` | Read-only initial import source |
| `sMPGWM.Game/assets/world/item_drops` → `/bundled-drops` | Read-only bundled PNGs for validation and previews |
| `tools/game_data_designer/exports` → `/exports` | Exported version folders available on Windows |

The database stores editable documents, indexed records and references, imported schemas, and original source bytes. Imported schemas are enforced by a SQLite `CHECK` calling the registered Python JSON Schema validator. Foreign keys and unique indices protect the reference index. Use the REST API for writes so document updates and reference index updates remain one transaction.

Validation covers the imported version 6 schemas, duplicate identifiers, and known references. Integer fields reject fractional, string, and boolean values. Numeric values must be finite. The same schema validator protects API writes and SQLite document constraints. Validation also checks ability dependencies and targeting, runtime slots, mass class thresholds at movement precision, equipment category/tier requirements, unique quality slot tiers, total slot capacity, ingredient modifier operations, and modifier tier coverage.

The designer checks crafting outputs and ingredients, starting cargo duplicates and capacity, equipment stacking, station loadout IDs, trading rates and provided ship polygons. Starting inventories can hold up to 4,096 stacks and must list each item ID once. Keep the `basic`, `advanced` and `superior` station loadouts. Set the trader buy rate at or below the sell rate.

Run `.\tools\game_data_designer\start.ps1` and reload the page. Compose uses a separate database file for the 6.0 schema. The first launch seeds it from the bundled game data and leaves earlier databases untouched. Edits and browser drafts remain tied to their original database. A fresh database reserves existing `game_data_v6.<minor>` folder numbers so the first export uses the next available revision after the highest existing one.

## REST operations

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/health` | Readiness and database status |
| GET | `/documents` | List imported documents |
| GET | `/document?path=ship_definitions.yml` | Read a document |
| PUT | `/document?path=ship_definitions.yml` | Replace a document using its JSON representation |
| GET | `/records?document=ship_definitions.yml` | List individually editable records and their internal IDs |
| POST | `/records` | Add a record with `{ "document": "...", "value": { ... } }` |
| PUT | `/records/{id}` | Replace a record; update known references if its public identifier changes |
| DELETE | `/records/{id}` | Delete an unreferenced record |
| GET | `/exports` | List successful exports |
| POST | `/exports` | Generate a versioned bundle of YAML and referenced loose PNGs |
| GET | `/designer/drop-texture?path=...` | Preview a bundled or staged PNG by its Godot path |
| POST | `/designer/drop-texture?pack=scrapyard&filename=scrap.png` | Upload raw PNG bytes and receive the staged Godot path |
| GET | `/designer/snapshot` | Consistent data revision, schemas, records, and reference metadata |
| POST | `/designer/validate` | Validate a full document against schemas and catalogue constraints without saving |
| POST | `/designer/commit` | Commit all drafts and export once, guarded by database identity/revision |
| GET | `/designer/restore-options` | List available version folders |
| POST | `/designer/restore` | Restore a folder, guarded by database identity/revision |

Record IDs are internal database IDs. Use record updates for renames so known references are updated with the record. A whole-document update is useful for settings and nested structures but is not a substitute for the record rename operation. Creating a record in a document with multiple collections also requires the `collection` field.

Example: read the ships through PowerShell:

```powershell
Invoke-RestMethod 'http://127.0.0.1:8766/records?document=ship_definitions.yml'
```

## Explicit exports

Individual CRUD calls and startup never create YAML. Click **Export current state** to export all saved entries, including newly created entries, to the next minor version. The button works with zero drafts and updates the displayed export version when finished. If drafts are pending, use **Commit drafts** to save and export them together; **Export current state** stays disabled until those drafts are committed or discarded. Each click creates a complete version folder under `tools/game_data_designer/exports`.

To export saved data through REST:

```powershell
Invoke-RestMethod -Method Post -Uri 'http://127.0.0.1:8766/exports' `
    -ContentType 'application/json' -Body '{}'
```

In the absence of previous 6.x exports, exports start at `game_data_v6.1` and increment the minor revision. Each exported document's `Version` matches its export revision, including documents whose entries stayed unchanged. `SchemaVersion` must remain `"6.0"`. Older document formats and authoring databases are rejected. Regenerate development data instead of migrating it.

Each version is a complete bundle. The `config/` directory arranges entity YAML by the game's local override paths, including `config/items/`, `config/ships/`, `config/gameplay/` and `config/asteroids/`. The `item_drops/` directory contains only the referenced loose PNGs. Export hashes cover both YAML and PNGs. Restore checks all references and stages the bundle's PNGs in the same transaction. A conflicting local PNG under the same name blocks restore. Exports omit schemas, comments and original formatting. The game reads universe and celestial definitions from bundled resources, so these two files require a development import for changes to take effect.

For development, use `tools/Import-GameData.ps1` with the dependencies in `tools/gameplay-validation-requirements.txt` to map YAML back into `assets/game_data/entities`. Keep schemas in `assets/game_data/schemas`. Loose PNGs still need installation under `user://item_drops/`. Use the bundled artwork for a fresh seed and restore the complete version folder to recover a project with uploads. Compose starts a fresh authoring volume for this format. Previous databases and exports are left untouched.

Exports never overwrite the game's source files or previous export folders. A failed export does not publish an incomplete version or advance the version counter. Review and copy the exported files into the game when ready.

## Operations and tests

The launcher also accepts Compose commands:

```powershell
.\tools\game_data_designer\start.ps1 logs --tail 100
.\tools\game_data_designer\start.ps1 down
.\tools\game_data_designer\start.ps1 up --build -d --wait
.\tools\game_data_designer\start.ps1 run --rm designer python -m unittest discover -s tools/game_data_designer/tests -v
```

Tests run inside the image and use temporary databases and export folders. Stopping with `down` preserves the named volume. Removing the volume discards authored data and export history; keep it when rebuilding. Source YAML changes are intentionally not synchronized over an existing authored database.

Pure frontend logic tests use Node's built-in runner (Node is not required by the app):

```text
node --test tools/game_data_designer/tests/*.mjs
```

The form and ship stat tests use Python with PyYAML to read the bundled schemas and definitions. Set `PYTHON` to the interpreter path if needed. The C# test `DesignerShipStatsTests` checks the same `tests/ship_stats_expected.json` against the runtime. When gameplay values change, run the C# test, review the new file it reports in its work directory, update the fixture, and rerun both suites.

For a browser check, install the application requirements, Playwright and its Chromium browser, then run `python -m tools.game_data_designer.tests.browser_smoke` from the repository root. This opens every entity file, checks rendered values and controls against the imported schemas, then exercises editing, conditional fields, draft conflicts, export and restore against an isolated database on a local ephemeral port. Set `DESIGNER_SEED` to use an alternate game data directory.

The Compose provider is [Docker Compose v5.8.1](https://github.com/docker/compose/releases/tag/v5.8.1), used through [Podman's Compose integration](https://docs.podman.io/en/latest/markdown/podman-compose.1.html). The application itself runs entirely in the container.
