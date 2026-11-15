# Enemy spawning

Status: runtime integration implemented; build, regression tests, and headless game startup verified. Manual visual and multiplayer checks remain outstanding.
Increment: 01.

Playtest configuration (2026-11-15): `sMPGWM.Game/config/config.cfg` now enables `use_dev_spawning_fixture=true` for development playtests. The original implementation default below was `false`, which explained the missing alien in the first playtest. Because `reload_config_on_start=true`, editing only the user config cannot enable the fixture persistently. Restart the game and start a fresh host session after changing the packaged config.

## Outcome

Spawn one stationary, hostile `alien_fighter` in a new host session when `use_dev_spawning_fixture` is enabled. Construct it through the existing world and ship construction path, replicate it to clients, and allow players to target, damage, and destroy it with the existing hitscan weapons.

The ship has no player owner and no agent driver. It receives no movement, aiming, firing, or ability commands. Existing passive resource processing and damage/death handling still apply.

## Scope and defaults

- The ship definition ID is `alien_fighter` everywhere; do not introduce an `enemy_ship` definition or a separate enemy ship scene/controller.
- Reuse the existing `alien_fighter` definition in `Ships.yml`, including its copied fighter base values, hostile texture, collider polygon, and two weapon fixture points.
- Add `AlienFighterLoadout` as a separate copy of `StartLoadout`, initially equipping the same items and weapon groups.
- Give the alien its own empty, functionless inventory, owned by the ship/entity lifecycle rather than a player session.
- Add `DevelopmentSpawningFixture` as a replaceable development-only source of spawn requests.
- Add the boolean config key `general.use_dev_spawning_fixture`, exposed as `GameConfig.UseDevSpawningFixture`.
- Reuse authoritative topology, gameplay state, hitscan, and death handling.

The fixture initially spawns exactly one `alien_fighter` within starter hitscan range of the spawning players, so they can engage it from their starting positions after aiming, without first travelling toward it. Spawn once per fresh host session, not once per joining player.

Implementation defaults for refinement: the config value defaults to `false`; enabling it creates the ship at world position `(640, 100)`, rotation `0`, velocity zero. This position is clear of the current player spawn grid and within the starter `vulcan_mk1` range of `800` world units for all ten initial player spawn positions. Keep the placement in the fixture and verify reachability against `NewWorldState.CreatePlayer` and starter weapon definitions when either changes.

Use the normal `ShipLoadout` and shared world `ItemStore`. Initialize equipment through `AlienFighterLoadout`, which duplicates `StartLoadout` in its own class so alien equipment can evolve independently. The alien's inventory remains empty after equipment initialization and has no UI, hotbar, loot, pickup, or player-transfer functionality. Do not create a `PlayerSession` or invoke `DevelopmentLoadout` for it.

Projectiles, enemy attacks, agent behaviour, movement synchronization extensions for autonomous ships, waves, respawn, loot, and a production spawning fixture are excluded.

## Existing integration points

| Area | Existing path | Implementation consequence |
| --- | --- | --- |
| Construction | `GameWorld.SpawnEntity` → `ShipFactory.Create` → `ShipController` / `ShipRuntime` / `ShipLoadout` | Reuse world-owned entities without creating a `PlayerSession`. |
| Session composition | `GameSessionFactory.Create` and its `SessionReady` initialization callback | Select and invoke the development fixture once, on a fresh host world before synchronization activates. |
| Hostility | `ShipRuntime.SetFaction` and `IsAllyOf` | Use explicit faction `2` for this fixture; current player spawning assigns faction `1`. Do not infer hostility from missing ownership. |
| Targeting | `ShipTargetPicker` scans `World.Entities`; `HitscanQuery` uses ship bodies and excludes living allies | Register the ship in the normal world collection, keep its collider enabled, and assign faction before publication. |
| Replication | World topology includes unowned entities; gameplay snapshots include all world ships and faction/health/death | Use existing entity mapping, topology, item baselines, and gameplay updates. |
| Stationary placement | `GameWorld.ApplyTopology` restores transforms for unowned entities | The topology transform is sufficient for this increment. Keep player movement snapshots and prediction unchanged. |
| Death | Existing damage handling retains an inert, ray-blocking wreck | Preserve that behavior; remove the entity during ordinary world/session cleanup. |

The current movement simulation and movement snapshot producer iterate player participants. That is compatible with this stationary increment. The player-dependent shot generation path also remains unchanged because the alien never fires.

## Completed ship definition

`alien_fighter` already exists in [Ships.yml](../../sMPGWM.Game/assets/game_data/Ships.yml). Use that entry as the source of truth; no additional YAML entry or schema change is needed.

- Texture: `res://assets/mocks/ship_hostile_reference.png`.
- Collider: all 35 supplied points, in the supplied order.
- Weapon fixture points: `[1, -15]` and `[1, 15]`, stored as the flat array required by the version 3 schema.
- Description, mass (`1.0`), health (`150`), and stat modifiers are copied from `fighter`.
- Modifiers: `Speed = 50.0`, `AfterBurnerSpeed = 50.0`, `RotationSpeed = 2.0`, `Acceleration = 0.1`, and `AfterBurnerAcceleration = 0.1`.

Verification completed: 61 existing ship-definition, ship-registry, and unified-catalogue tests passed using existing test binaries with `--no-build --no-restore`. A fresh test build was blocked by an `EditorPlugin` reference error in `addons/godotsteam_csharpbindings/Plugin.cs`. Texture import and visual collider alignment in Godot still require verification during runtime integration.

## Remaining implementation sequence

### 1 Expose the development configuration

Add `use_dev_spawning_fixture=false` to `[general]` in `sMPGWM.Game/config/config.cfg` and load it into `GameConfig.UseDevSpawningFixture` using the existing configuration system.

- Missing values in an older user config fall back to the packaged default through `ConfigLoader`.
- Validate that the effective value is a boolean; report malformed values through the existing configuration failure path.
- Read the flag during session creation; changing it does not spawn/remove ships in an already running session.
- Keep it independent of `use_dev_loadout`: either flag can be enabled without the other.
- Preserve existing configuration checksum compatibility. The flag participates in the checksum, so peers must use matching effective config values; only the host executes the fixture.

### 2 Add AlienFighterLoadout and the empty inventory

Create `sMPGWM.Game/Scripts/GamePlaySystem/AlienFighterLoadout.cs` with the matching namespace. Copy `StartLoadout`'s equipment selection, definition validation, and equip procedure into this separate class. Do not implement it as a delegation to `StartLoadout.Equip`: future player-loadout changes must not implicitly change alien equipment.

Initial equipment:

| Slot | Item definition |
| --- | --- |
| `engine` | `mock_standard_engine` |
| `hull` | `mock_standard_hull` |
| `shield_generator` | `mock_standard_shield_generator` |
| `reactor` | `mock_standard_reactor` |
| `battery` | `mock_standard_battery` |
| `weapon_fixture` | `mock_standard_weapon_fixture` |
| `weapon_1` | `vulcan_mk1` |

Assign `weapon_1` to the primary group and leave the secondary group empty, matching `StartLoadout`. The installed hitscan weapon remains idle because the alien receives no firing commands. Keep this loadout independent of `use_dev_loadout` and validate its referenced definitions during the normal definition-validation path.

Create an `InventoryController` for the alien using the same world `ItemStore` as its equipment. The copied equip procedure may temporarily stage newly created items in this inventory and transfer them into equipment, as `StartLoadout` does. Before publishing the ship, every inventory slot must be empty; add no spare items or development inventory examples.

Attach inventory ownership to the ship/entity lifecycle without introducing a player binding. Dispose it on construction rollback and entity/world cleanup. Keep it inaccessible to gameplay interactions and client transfer requests. Reconstruct an empty inventory when restoring or creating an alien replica; restore or replicate equipped items through the existing authoritative equipment path instead of running the loadout again. An always-empty inventory requires no new content replication protocol in this increment.

### 3 Establish the reusable spawn operation

Provide a narrow host-side operation for creating a world-owned hostile ship through `GameWorld.SpawnEntity` and `ShipFactory.Create`. Keep ship definition, transform, and faction as explicit spawn inputs. The fixture supplies those inputs; construction, registration, validation, and cleanup belong to the reusable operation.

Construction order:

1. Validate authority, definition, finite transform, and available world entity capacity.
2. Create a unique entity ID and construct the ship with the world's shared item store and authoritative loadout.
3. Create its inventory, apply `AlienFighterLoadout`, and verify the inventory is empty after equipment transfers complete.
4. Assign faction `2`, zero velocity, clear input, and leave `ControllingPlayer` unset and local control disabled.
5. Initialize health, shield, and energy through the existing resource initialization path after equipment is installed, and establish the resulting movement/runtime configuration.
6. Register and announce the completed ship through the existing entity-spawn event and replication path.

The current public `SpawnEntity` announces immediately after its default initialization. Add the smallest suitable initialization seam so faction, inventory, equipment, and resources are ready before `EntitySpawned` observers run. Preserve the existing player and replica construction paths. Roll back the entity, inventory, loadout, and runtime if construction fails; publish no partial ship or orphaned items/containers.

Do not add recurring polling, independent `_Process`/`_PhysicsProcess` callbacks, or a new spawning RPC. A later production fixture must be able to call the same operation without depending on `DevelopmentSpawningFixture` or development config.

### 4 Integrate DevelopmentSpawningFixture

Create `sMPGWM.Game/Scripts/GamePlaySystem/DevelopmentSpawningFixture.cs`, with a matching namespace. Keep its responsibility limited to the development spawn arrangement: exactly one `alien_fighter` within starter hitscan range of the initial player spawn positions, the fixed transform, and hostile faction. Ensure the placement does not overlap player ships and provides a clear shot under existing collision and ally-filtering rules.

Select it in the session composition root when `UseDevSpawningFixture` is enabled. Invoke it after the new host's player ship exists and before synchronization activation/initial authoritative publication.

- Execute only for `NetworkRole.Host` and a fresh world.
- Guard application per session so repeated readiness callbacks cannot duplicate the ship. Avoid a process-wide static flag that would prevent spawning in the next session.
- Do not invoke it during client topology application, player join/reconnect, or restored-world startup. A restored world retains its saved entities and must not be reseeded, even if the flag is enabled.
- Reset fixture lifecycle state through normal session disposal. A new fresh session gets one new alien.
- Keep the development-only nature clear in the class documentation. Any test-only hooks in game code must use the repository's unique `TEST-SUPPORT` markers with their actual consuming test classes.

### 5 Verify targeting and replication

Ensure the alien is included in authoritative world topology and receives a numeric network entity index. Reuse the existing ordering of entity mapping, topology, item state, and gameplay baselines; faction, installed equipment, weapon groups, and resources must be applied before the client becomes gameplay-ready. Clients must not generate their own starter equipment.

Both host and remote players must be able to hit the alien using their existing hitscan weapons. Damage is resolved on the host using the installed shield and armor before health, following existing combat rules; resource/death state converges through reliable gameplay replication. Ally filtering must continue to protect other player ships. Existing targeting selection can discover the alien, while ability relation rules still apply; an ally-only ability does not become usable on it.

Joining and recovering clients must reconstruct the current stationary transform, installed equipment, weapon groups, and current resource/death state, including a previously destroyed alien's wreck. Do not re-equip or reset resources when applying subsequent topology updates or restoring a saved world. Normal world cleanup must dispose the alien and its inventory without changing player participant counts or consuming a player slot.

No new network payload is expected. If a necessary gap requires one, follow the project contract: arrays and scalar values only, predefined positional fields, and numeric entity references.

## Acceptance criteria

- With the flag disabled, a fresh session contains no fixture-created alien.
- With the flag enabled, a fresh host session contains exactly one `alien_fighter`, in addition to player ships. Clients create no fixture entities independently.
- Players at each of the ten initial spawn positions can aim and hit the alien with the starter hitscan weapon without moving closer. The alien does not overlap any player spawn, and joining players do not trigger additional alien spawns.
- The alien uses the supplied texture, 35-point collider, two fixture points, and copied fighter base values. Its initialized health is `150/150`; shield, energy, and effective equipment stats follow `AlienFighterLoadout` and existing initialization rules.
- `AlienFighterLoadout` is a separate class initially matching `StartLoadout`'s seven equipped items and primary weapon group, independent of `use_dev_loadout`.
- The alien owns an inventory with all slots empty after assembly. It exposes no inventory interactions, hotbar, loot, pickups, or player transfers; the inventory is cleaned up with the entity.
- The alien has faction `2`, no player binding, zero velocity, and no driver. Position and rotation remain unchanged across normal simulation/network ticks.
- Host and remote-player hitscan shots can damage and kill it through existing combat processing. It never fires back.
- Equipment, shield, energy, health, and death agree on all peers. Lethal damage produces the existing inert, ray-blocking wreck without respawn.
- Joining, reconnecting, restoring, and repeated readiness callbacks do not create duplicates, reset damage, or revive a wreck.
- A session with 10 player participants can also contain the alien; enemy entities do not consume player capacity.
- Stopping and restarting a fresh session produces clean teardown followed by exactly one new fixture ship when enabled.
- Player construction, movement prediction, firing, and ally filtering retain their current behavior.

## Verification plan

| Coverage | Verification |
| --- | --- |
| Definition and construction | Extend ship registry/factory coverage for exact geometry, fixtures, copied base values, initialized health, texture, and absence of player ownership. |
| Loadout and inventory | Verify the seven initial items, weapon groups, shared item store, empty inventory after equip, no client-side item generation, rejection of unauthorized transfers, and cleanup of items/containers on failure and teardown. |
| Config and fixture lifecycle | Cover disabled/enabled modes, boolean validation/default fallback, both dev-loadout settings, host/client roles, duplicate invocation, fresh-session restart, and restored-world skip. |
| Hitscan integration | Verify starter weapon reach and a clear shot from all ten initial player spawn positions using Godot physics and the actual alien polygon; assert existing shield/armor handling, health loss, lethal transition, wreck collision, and unchanged allied-player filtering. |
| Replication and restoration | Extend topology/item/gameplay coverage for an unowned alien and 10 player bindings; verify late join, recovery, and world restoration preserve equipment, weapon groups, faction, transform, damaged resources, and death while retaining an empty inventory. |
| Multiplayer smoke test | Host plus client with matching config: inspect the stationary ship, fire from both peers, kill it, join after damage/death, and repeat with the fixture disabled. Exercise GodotSteam MultiplayerPeer; use existing ENet tooling for automated checks where applicable. |

Run the relevant tests during implementation, then the solution regression suite (`dotnet test sMPGWM.sln --no-restore --verbosity minimal`) and `git diff --check`. Check the sprite/collider alignment visually in Godot. Record completed verification and any transport limitations in this document when implementation is finished.

## Completion boundary

This increment is complete when the configurable development fixture creates a correctly assembled, stationary, replicated alien that players can damage with existing hitscan combat. Replacing the fixture must require changing spawn policy at the composition root, without replacing ship construction or replication.

## Implementation verification (2026-11-15)

- Added the disabled-by-default boolean config, independent alien loadout, session-scoped fixture, and host spawn operation with pre-publication initialization.
- Alien inventories use the world item store, remain empty, and are reconstructed by the factory on replica/restoration paths and disposed on rollback/teardown.
- `dotnet test sMPGWM.sln --no-restore --verbosity minimal`: passed (633 outer tests, including the Godot integration runner). New Godot tests cover initialized publication, duplicate prevention, restoration without reseeding, authority, and inventory cleanup.
- Godot 4.7.2 headless main-project launch ran for 300 frames and exited successfully; Steam initialized and the start menu loaded.
- Manual sprite/collider inspection, all-ten-position physics shots, and a two-peer GodotSteam combat/late-join smoke test have not been performed.

### Playtest follow-up

- Enabled the fixture in the development config. The alien spawns 260 units above the initial host ship.
- Added enabled/disabled coverage through real session creation, 60 physics steps, teardown, and restart in `GameSessionFactoryTests`. The full solution suite passed again.
- Ran `sMPGWM.Tests/NetworkSystem/enemy_spawning_smoke.gd` against the main game project. It entered an active LAN host session, verified exactly one visible hostile sprite at `(640, 100)` with a 35-point collider, returned to the start menu, and exited with code 0. This verifies the real scene/startup path, beyond the previous start-menu-only smoke check.

### Uniform ship inventory construction

- Every factory-created ship now owns an empty inventory, independent of ship definition, player ownership, or authority. `ShipFactory.Create()` initializes the inventory through `ShipController.CreateInventory()` before returning. Callers use the non-null `EntityInventory` property directly; partial-construction cleanup remains inside the factory and ship lifecycle. Role-specific loadouts populate equipment separately. Existing player-session inventories remain separate.
- Restoration reserves saved item/container IDs before constructing ships, preventing collisions with their new empty inventories.
- Nine `ShipInventoryTests` cases cover uniform creation, repeated initialization, player and world ships, replicas, restoration, saved-ID collisions, and cleanup. The solution regression suite passed.
