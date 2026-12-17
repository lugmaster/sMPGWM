# Ability rework and implementation plan

**For review.** The YAML excerpts illustrate the proposed format. The game still uses its existing schema.

[Amplifier](#psionic-amplifier-and-reusable-runtimes) · [Cooldowns](#cooldown-ownership) · [Psionic Drain](#psionic-drain) · [Enemy energy](#flat-enemy-energy) · [Consumables](#consumables) · [Infection](#infection) · [Rockets](#hazardous-rocket-launchers) · [Implementation plan](#implementation-plan)

The central decision is to **reuse one ability across sources**. For example, an installed Infection runtime and a hazardous rocket apply the same status. The runtime can cost 15 energy and take three seconds to recharge while the rocket infects every surviving hostile in its blast for free. Both contribute to the same five-stack limit on a target.

| What the mod author wants to change | Where it belongs |
|---|---|
| Which skill a runtime, module, drone, kit, enemy or projectile can use | Its `Abilities` entries |
| Energy cost and cooldown for one source | The corresponding entry on that source |
| Valid targets, action and caster restrictions | Ability and targeting definitions |
| What happens immediately | Effects such as restore, cleanse, launch or create an area |
| Duration, stacking, stat changes and expiry | Behaviour definitions |
| Rocket speed and steering, blast size, tier damage | Flight, projectile and weapon respectively |

The three-slot limit, runtime swap lock, cooldown ownership, enemy energy model, Infection cap, cloud fade and rocket damage are settled. The field names, initial energy costs, UI interactions and edge cases marked as proposals are for review.

## Ability sources

Remove `Availability`, the implicit `AllShips` source, `CooldownMs` and `Costs` from ability definitions. Replace the existing `AbilityIds` lists and enemy-specific cooldown format with one `Abilities` format. Each entry supplies an `AbilityId`, `CooldownMs` and `Costs`. An empty list means free. A zero cooldown means no delay. Drones, kits and runtimes require a positive cooldown. Each psionic runtime also requires a positive energy cost.

The host resolves an entry from the actual source. A player can request an ability from installed equipment or an equipped consumable with stock. A hotbar assignment alone grants nothing. Only a host-confirmed projectile impact can activate that projectile's abilities. Enemy definitions use the same entry format for their built-in actions. Never accept costs, cooldowns or impact recipients supplied by a peer.

Both shield generators grant `shieldRecharge`. Keep cloak, shield block and teleport on their existing modules. The `psionic_amplifier` exposes the abilities of the runtimes installed in it. Correct every reference to the amplifier ID across data, tests and documentation.

### Psionic amplifier and reusable runtimes

The equipped `psionic_amplifier` has **three slots**. Each accepts one reusable `psionic_runtime` item. Each runtime provides exactly one skill and defines its activation cost and cooldown. Every installed runtime is active while the amplifier is equipped. An empty amplifier grants no skills. Cargo alone grants none. Casting spends ship energy and keeps the runtime installed.

| Runtime item | Skill |
|---|---|
| `psionic_runtime_disruptive_explosion` | `disruptiveExplosion` |
| `psionic_runtime_remove_disrupted` | `removeDisrupted` |
| `psionic_runtime_infection` | `infection` |
| `psionic_runtime_remove_infection` | `removeInfection` |
| `psionic_runtime_delayed_explosion` | `delayedExplosion` |
| `psionic_runtime_psionic_drain` | `psionic_drain` |

Reject duplicate runtimes and duplicate skills within one amplifier, including modded variants granting the same skill. Keep the existing restriction on equipping two identical high-tech modules. The host checks eligibility using the slot configuration and item category in YAML. A mod can add another runtime by defining its item and skill references without editing a C# list.

Store the three occupied or empty positions on the physical amplifier. Preserve each installed runtime's item identity and slot when the amplifier moves. Install, remove and swap through a single host-validated inventory transaction. A swap can return the outgoing runtime to the incoming item's cargo position. If removal has no destination, leave the original installation intact. A runtime can never be in cargo and installed at the same time.

**A runtime on cooldown stays in its slot until the deadline.** The host rejects moving, removing or replacing it during that period. Other ready slots remain editable. Show the remaining time on the locked slot and its shortcut. If the amplifier moves, preserve its installed runtimes and their deadlines.

Recompute grants on any slot change even when the amplifier's identity stays the same. Revoke removed skills and cancel pending casts from their previous source. Keep active effects and projectiles that the host already committed. Include the slot contents in item snapshots, transfers and restoration. For example, encode an occupied slot as `[runtimeEntityId, itemCatalogueIndex, cooldownDeadlineTick]` and an empty slot as `[]`. Reject repeated identities across installed runtimes and inventory items.

Example fields for the amplifier, an Infection runtime and a hazardous projectile illustrate independent tuning. The runtime and projectile resolve to the same ability, effect and stacking rules.

```yaml
Id: psionic_amplifier
CategoryId: hightech_slot
RuntimeSlots:
  Count: 3
  CategoryId: psionic_runtime
```

```yaml
Id: psionic_runtime_infection
CategoryId: psionic_runtime
Abilities:
  - AbilityId: infection
    CooldownMs: 3000
    Costs:
      - StatId: energy_storage
        Amount: 15
```

```yaml
# hazardous_rocket
Abilities:
  - AbilityId: infection
    CooldownMs: 0
    Costs: []
```

### Cooldown ownership

| Source | Rule |
|---|---|
| Consumable | Use one item per successful activation, then start the cooldown for that consumable type on the ship. Splitting stacks, moving items or using another shortcut cannot bypass it. |
| Equipment | Each physical equipment instance has its own cooldown for each ability. Preserve timers when that item moves between slots. |
| Projectile | Each projectile instance gets its own impact activation. Two rockets from the same launcher can both infect the same ship. Each checks the firing ship's energy once for its entire blast. |
| Psionic runtime | Each installed skill cools down independently. Using Infection locks its runtime in place and leaves the other two skills available. |

Use the source identity and ability together for cooldown lookup, hotbar display, replication and restoration. Validate the specific equipped item, installed runtime or cargo stack again on activation. Enemy actions use the enemy instance and its configured ability entry. Never use the ability ID alone to decide readiness.

### Multi-ability equipment

The proposed inventory UI shows the three runtime slots when inspecting the amplifier. Players can drag an installed skill to a hotbar cell. Dropping an entire multi-ability item offers a list of available skills with icons, costs and cooldowns. Revalidate the source and cell when the player confirms. Cancel without changing the existing binding if the equipment changes. Continue assigning single-ability equipment in one drop.

The hotbar should show the cooldown and energy requirement for the actual source of that binding. Keep a shortcut bound to the selected skill. A runtime swap must never silently change which skill a key activates. Disable the shortcut until that skill is available again.

### Equipment effects

| Ability | Delivery and result |
|---|---|
| `disruptiveExplosion` | Fire an EMP toward a selected hostile ship. A contact disrupts eligible hostile ships within 200 units. |
| `removeDisrupted` | Cleanse removable disruption from self or an ally. Restore 10% of maximum stored energy even when no disruption was removed. |
| `infection` | Apply one Infection stack directly to a hostile ship. |
| `removeInfection` | Cleanse up to three Infection stacks from self or an ally. |
| `delayedExplosion` | Attach a charge to a hostile ship. After two seconds, inflict 100 physical damage within 200 units of the carrier, including the carrier. Disarming or death cancels that charge. |
| `psionic_drain` | Place a stationary cloud. Halve hostile ships' maximum energy storage and strip removable production buffs once on application. Restoring capacity does not refill energy. |
| `shieldRecharge` | Restore 50% of effective shield capacity to the caster, capped at maximum. |

Use the existing 600-unit limit on selected ship targets. The caster cannot activate a cleanse while disrupted. An undisrupted ally can help. The proposed shield rule keeps existing downtime intact and rejects a recharge when the shield is full, disabled, cloaked or still in downtime.

### Psionic Drain

Select a world point within 600 units of the caster. Preview the 200-unit radius. Allow placement over ships or empty space and validate finite coordinates and range on the host. The cloud stays at that point for five seconds. Expose range, radius, duration, affected targets and the behaviour reference in YAML. Overlapping clouds never stack the storage penalty.

Use a single status per target and behaviour with `MaxStacks: 1` and `FadeOutMs: 1000`. Keep track of all contributing clouds. The first entry clamps capacity to 50% and removes eligible production buffs once. Additional entries keep the same stack at full strength. On last exit or last cloud expiry, restore capacity linearly over 60 physics steps. After half a second a ship with 100 base capacity can store 75. After one second it can store 100. Actual charge increases only through ordinary energy gain. Re-entry during the fade restores the full penalty without re-running the first application hook. Remove the stack at the end of the fade.

Use an area effect with a finite lifetime and a reference to `energyStorageMalfunction`. Keep point targeting independent of teleport collision checks. Extend the existing circular area system beyond fixed continuous-damage sources. Support temporary sources with numeric identities, faction filtering and expiry. Show the area to peers and restore active clouds with their original deadlines, membership and fade progress. Restoring a cloud must never strip a newly gained buff a second time.

## Flat enemy energy

Give each enemy numeric `EnergyProduction`, `EnergyConsumption` and `EnergyStorage` in `enemies.yml` and `EnergyPerShot` on its weapon. Use the existing energy system and stat modifiers without creating equipment or inventory items. Fresh enemies start with full storage. Restored enemies retain their current charge.

The host applies production minus passive consumption every physics step and charges each admitted shot and activated ability its configured cost. Preserve simulation order. Express enemy cooldowns in milliseconds like all other sources. Insufficient energy prevents the action without advancing the shot sequence or starting a cooldown. Reevaluate power and clamp current storage when a modifier changes. Treat the enemy reactor and battery as intrinsic systems with no equipment identities. Apply the same rules to AI and player ships for production penalties, capacity loss, depletion and recovery.

For an initial balance test, give the alien fighter 40 production per second, 10 passive consumption per second, 20 storage and a two-energy laser shot. Its current 15 shots per second use exactly the remaining 30 energy per second. Sabotage reduces production to 30. A continuously firing fighter then draws 10 energy per second from storage, enough to affect its fire rate before the 2.5-second debuff ends. These values are proposed tuning for the bundled fighter.

The current AI chooses self and squad support targets. Charging energy for its actions and making it susceptible to the new debuffs fits that behaviour. Adding offensive AI tactics for point-targeted abilities would require separate targeting decisions. Flag incompatible enemy ability assignments during validation so modders can see what the AI can use.

## Consumables

**Confirmed targeting.** Drones can target your ship, an ally or an enemy. Kits apply immediately to your ship only. The consumable category overrides the shared ability's ship relation. Range, visibility, life state and mechanical requirements still apply. Other sources keep their own targeting rules.

Keep the `consumable` inventory tab. Its only item categories are `drone` and `kit`. Require exactly one ability per consumable. Identify items by their type and stable category ID so changing a display name cannot change eligibility.

| Item | Ability | Result |
|---|---|---|
| `salvage_drones` | `salvageDrones` | Revive any eligible wreck with up to 50 health. |
| `repair_drone` | `raiseHealth` | Restore 35 health to any living ship. Keep the three-second cooldown and icon from the duplicate `heal` ability. |
| `shield_stabilizing_drone` | `shieldCapacityBoost` | Add 50 maximum shield for 30 seconds. Normal recharge fills it. |
| `disrupter_drone` | `disrupted` | Disrupt any living mechanical ship for 1.5 seconds. |
| `sabotage_drone` | `energyProductionPenalty` | Reduce the target's energy production by 25% for 2.5 seconds. |
| `battery_drones` | `energyProductionSurge` | Increase the target's energy production by 25% for 2.5 seconds. |
| `weapon_kit` | `overheating` | Raise your own attack speed by 50% for five seconds, followed by a 75% penalty for 2.5 seconds. |
| `mining_kit` | `miningEfficiencyBoost` | Increase the fraction of mined material your ship recovers. |

Keep one tool fixture position per equipped consumable type. Stacks stay in cargo. On successful activation spend one unit, deduct the configured energy cost and start the cooldown together. Reject stale, invalid or unaffordable requests without spending anything. Keep empty shortcuts disabled until resupply.

For example, a mod could add a second repair drone with a shorter cooldown and an energy cost. This proposed entry in `items/consumable.yml` reuses the existing repair effect, range and icon from its ability.

```yaml
- Id: rapid_repair_drone
  DisplayName: Rapid Repair Drone
  CategoryId: drone
  Description: "Spend 10 energy to restore 35 health to any living ship in range."
  StackLimit: 20
  Mass: 1
  Abilities:
    - AbilityId: raiseHealth
      CooldownMs: 1500
      Costs:
        - StatId: energy_storage
          Amount: 10
```

Changing the display name or adding the drone to a different stack leaves its cooldown unchanged. A different drone definition has its own cooldown even when it uses `raiseHealth`.

### Proposed defaults for playtesting

* Reject healing a full-health ship and boosting a ship without a shield generator. A rejected action leaves cargo, energy and cooldowns untouched.
* Apply the weapon kit to the user only. Apply the overheating penalty on expiry or early removal, including energy depletion, except on death. Keep the 15-second cooldown.
* Give the mining kit a self-targeted bonus of 20 percentage points for ten seconds. Add the bonus after item upgrades and cap efficiency at 100%. The base laser goes from 65% to 85%. Resolve the bonus on each mining pulse and show the same value in scanner estimates and ship stats. Keep mining impact and pulse frequency unchanged.
* Preserve the ability, effect and behaviour for `onDeathFailSafe` for use in mods. Remove its mock item from the development inventory.
* Use the corrected spellings `disrupter_drone` and `hazardous_rocket_launcher_mk1` through `hazardous_rocket_launcher_mk5`. Put reusable runtimes under Modules. Keep only drones and kits under Consumables.

## Infection

The amplifier and hazardous rockets apply the same `infection` behaviour. Move the periodic modifier from `maxHealthRot` into that behaviour. Remove the standalone rot ability, effect and behaviour.

* Each independent stack lasts five seconds and immediately reduces speed, afterburner speed and energy production by 5% of baseline. Keep up to five stacks across all casters and replace the oldest on overflow.
* Every second each active stack reduces the ship's maximum health by another 2% of baseline. Keep the existing first tick after one second and expiry before the tick at five seconds. Skip blocked ticks during invulnerability.
* Sum the earned penalties of all active stacks and cap their combined contribution at 20% per ship. Store progress for each stack separately. Removing a stack drops only its contribution, then the cap applies again. Clamp current health to the effective maximum. Restoring capacity never heals.
* `removeInfection` cleanses up to three oldest removable stacks, including their accumulated penalties. Grant `infected` while at least one stack is active. Infection immunity blocks new applications and suppresses existing penalties while their timers run.

For three simultaneous stacks on a 200-health ship, the effective maximum is 188, 176, 164 and 160 at seconds one through four. It returns to 200 at second five. A ship that started at full health and took no other damage has 160 health left.

Express the per-target limit as a numeric field on `PeriodicAccumulator` in the same units as its modifier. Group by behaviour definition and target when applying the cap. A mod can tune the interval, per-tick value, cap, duration, stacking and cleanse independently.

## Hazardous rocket launchers

Add `hazardous_rocket_launcher_mk1` through `hazardous_rocket_launcher_mk5` as medium weapons. Use the standard rocket's flight, 100-unit blast radius, guidance, upgrades, presentation and two-second reload. Deal 75% of the standard tier's base physical damage. Apply the same Infection as the amplifier once to each eligible hostile ship in the blast, including blasts against world geometry. A direct hit never counts twice. Stations can take blast damage. Neither stations nor allies receive Infection. A missed rocket expires silently.

| Tier | Standard damage | Hazardous damage |
|---|---:|---:|
| Mk1 | 120 | 90 |
| Mk2 | 190 | 142.5 |
| Mk3 | 276 | 207 |
| Mk4 | 378 | 283.5 |
| Mk5 | 496 | 372 |

### Projectile composition for mods

The current catalogue repeats flight settings for every rocket tier. Hercules damage lives on the weapon, rocket damage lives in `AreaDamage`, and the unused `infectionProjectile` ability launches an extra `infectionBolt`. Give each part a single responsibility.

* **Weapon** defines base damage, damage source, presentation, supply and firing cadence. Tier changes affect these values. The existing upgrade system resolves outgoing damage at launch.
* **Flight** defines movement, collision, expiry and optional guidance. All ten rocket launchers use one flight definition.
* **Projectile** references the flight, defines direct contact or a blast radius, and lists the abilities it triggers on impact. A weapon or a `LaunchProjectile` effect can launch the same projectile.
* **Ability** resolves the effect against eligible recipients. A selected ship must be within casting range. A projectile uses its contact or blast geometry for reach, so a rocket can infect ships beyond the amplifier's range. Apply faction, life state and immunity filters in both cases.

On contact the host checks each projectile ability once for the whole impact against the firing ship's energy and that projectile instance's cooldown. Charge once for an accepted activation even when several ships are hit. Normal physical damage always resolves, including when the ability is unaffordable or on cooldown. The stock hazardous rocket uses a free activation and zero cooldown. A first-contact projectile ends after one impact, so a timer on that instance cannot throttle subsequent shots. Launcher cadence and reload control the firing rate.

The proposed YAML for a hazardous Mk2 uses one reusable projectile across all five tiers.

```yaml
# projectile_definitions.yml
Flights:
  - Id: guided_rocket
    Speed: 750
    MaxLifetimeMs: 3000
    Collision: FirstHostileShipOrWorld
    ExpireWithoutImpact: Discard
    Guidance:
      TurnRateDegreesPerSecond: 90
      BreakAngleDegrees: 60
ProjectileDefinitions:
  - Id: standard_rocket
    DisplayName: Standard Rocket
    Description: "Explodes on first contact."
    FlightId: guided_rocket
    BlastRadius: 100
    Abilities: []
  - Id: hazardous_rocket
    DisplayName: Hazardous Rocket
    Description: "Infects hostile ships caught in the blast."
    FlightId: guided_rocket
    BlastRadius: 100
    Abilities:
      - AbilityId: infection
        CooldownMs: 0
        Costs: []
```

```yaml
# items/medium_weapon.yml
- Id: hazardous_rocket_launcher_mk2
  DisplayName: Hazardous Rocket Launcher Mk2
  Tier: 2
  CategoryId: medium_weapon
  Description: "Fires a guided rocket that infects hostile ships in the blast."
  Archetype: RocketLauncher
  DeliveryType: Projectile
  ProjectileId: hazardous_rocket
  PresentationId: rocket_standard
  DamageSource: physical
  Damage: 142.5
  Mass: 5
  AttackSpeed: 1
  EnergyConsumption: 5
  Supply:
    Mode: Ammunition
    AmmoCapacity: 1
    ReloadDuration: 2000
```

Use the same model for `disruptiveExplosion`. The installed runtime charges the caster to launch `empBall`. That projectile has a 200-unit blast and a free `disrupted` ability entry. The drone triggers `disrupted` directly with its own cooldown. Remove `ImpactEffectId` from `LaunchProjectile` so there is only one source of impact actions. Keep `SearchArea` for effects such as delayed detonation.

For the EMP, propose a `PresentationId` on the launch effect and a shot from the caster toward the selected ship's position. Use the existing 800-unit speed and five-second lifetime. The EMP has no physical damage. Its blast filters for hostile mechanical ships. The existing `MechanicalOnly` targeting flag needs a corresponding ship and enemy field. Mark the current ships as mechanical and allow mods to opt out. Validate impact targeting at load time so the host never needs a second player selection.

Resolve these references at catalogue load. Validate cycles across abilities, effects, projectiles and behaviours, including a projectile ability that would launch the same projectile. Capture the effective flight, impact, shooter, faction, presentation and outgoing damage at launch. Equipment changes after launch do not change the result. Remove the separate `infectionProjectile` ability and effect, `infectionBolt` projectile and redundant tier-specific flight definitions.

Use the same host collision sweep and blast overlap test for damage and effects. Determine recipients once per contact, resolve physical damage and apply the configured effect to surviving eligible ships. A radius upgrade changes both damage and infection coverage. A shield hit still permits infection. Immunity can block the effect independently of damage.

For multiple impact entries, the proposed order is their order in YAML. Spend energy only if at least one recipient accepts the ability. If the firing ship no longer exists, skip paid activations and resolve free ones using the faction and attribution captured at launch. Guard against reusing a destroyed ship's identity when charging energy.

## Implementation plan

The existing catalogue can describe effects that [AbilityPreparer](../../sMPGWM.Game/Scripts/AbilitySystem/AbilityPreparer.cs) currently rejects. Adding item references alone would leave the amplifier and several other sources unusable. Implement the shared execution rules before enabling those entries in the development loadout.

### 1. Make the source authoritative

* Update `AbilityDefinition`, `GameplayDefinitionParser`, `ItemDefinitionParser`, `ShipDefinitionParser`, the YAML schemas and bundled data together. Replace bare ability IDs with typed source entries. Remove `AbilityAvailability`, `AllShips` and the old enemy cooldown format throughout code, loadouts and tests. Remove any path that activates a skill using only a string grant and bypasses its actual source.
* Change `AbilitySet`, `AbilitySelection`, `ShipController.RequestAbility` and `AbilityRuntime` to resolve the exact source entry at execution. Revalidate ownership, selection, target, blockers, costs, stock and cooldown before committing. Keep cloak's cooldown starting on exit. Preserve the existing single commit that publishes inventory and gameplay state together.
* Update `AbilityCooldownState`, `ShipRuntime.Cooldowns` and the hotbar to use source-aware timers. Track equipment deadlines with their items, ship-local consumable deadlines by catalogue index and impact deduplication with each projectile.

**Acceptance.** A forged, stale or removed source cannot cast. Two copies of a module have separate timers. Two stacks of one drone share a timer. The same Infection has different costs on its runtime and projectile. Rejecting an action preserves its resources and cooldown.

### 2. Add runtime slots and split the consumable categories

* Add `items/psionic_runtime.yml`, register its schema and expose `RuntimeSlots` on eligible equipment. Keep the `consumable` tab and replace the old item category with `drone` and `kit`. Use stable IDs and item types in `ItemHotbarPolicy`, equipment validation and filters. Remove mock consumables and the duplicate `heal` ability.
* Extend `ItemEntity`, `ItemStore` and `ShipRuntime.Equipment` for install, swap, removal and grant updates. Preserve identities on copy, upgrade, transfer, storage and restore. Update the inventory panel, tooltips, hotbar assignment and `LoadoutDefinitionValidator`. Reject configurations with more than three entries, duplicate skills, missing items or invalid categories.

**Acceptance.** With three different skills installed, casting one locks only its slot. Removing it one tick early fails and removal at the deadline succeeds. A full cargo hold cannot duplicate or destroy an item. Replacing a ready runtime changes the available skills immediately. Changing a category's display name has no gameplay effect.

### 3. Execute effects and timed behaviours

* Extend `AbilityPreparer`, `AbilityDefinitions`, `ShipRuntime.Abilities` and `ShipEffectState`. Prepare reusable effects by reference, including sequences, resource restoration, removal selectors, damage, area search and apply, expire and remove hooks. Support independent stacks, discard, refresh, replacement, immunity and suppression. Preserve original caster and faction on delayed actions.
* Use simulation ticks for expiry and periodic progress. Recompute capacities, conditions and movement when modifiers change. Support health maximum, speed, afterburner speed, energy storage and mining efficiency in the relevant stat paths. Apply the mining bonus in `GameWorld.Mining` and the scanner. Prevent an expiry hook from also running as an early removal.

**Acceptance.** Test the Infection example above at 60 physics steps per second, staggered casts, partial cleanse, a sixth stack and immunity. Check shield downtime, health clamping, energy restoration, removal of production buffs, overheating on power loss and cancellation of a delayed charge when its carrier dies.

### 4. Integrate enemy energy and temporary clouds

* Populate intrinsic energy stats in `ShipDefinitionParser`. Update `ShipRuntime`, `ShipRuntime.Weapons` and `AgentAbilityController` to respect energy for AI. Replace tests that currently require zero enemy energy and free casting.
* Extend `AbilityTargetingController` and host command validation for point selection. Add a reusable area creation effect and timed sources to `AreaEffectSimulation`. Keep continuous damage from existing sun areas working. Merge overlapping contributors before changing a target's stack or starting its fade.

**Acceptance.** Check flat enemy charge at spawn, sustained firing, exhaustion and recovery. Reject non-finite and out-of-range points. Test a cloud cast on empty space, late entry, overlap, re-entry halfway through the fade, immunity, expiry and no repeated stripping of buffs.

### 5. Unify projectile delivery and add the hazardous launchers

* Split flight and projectile data in `projectile_definitions.yml`. Update `ProjectileDefinition`, `WeaponSimulation`, `ProjectileFlight` and `ProjectileBlast` for host-confirmed impact abilities. Reuse the flight pool for weapon and ability launches. Preserve guidance, world collision, station damage, corrections and visual events.
* Move tier damage to each weapon and update the item parser, weapon compiler, `EquipmentUpgradeRules`, damage previews, tooltips and existing rocket documentation. Keep Hercules direct hits and ordinary rockets working. Register the EMP presentation and remove obsolete projectile effects and references.

**Acceptance.** Compare all ten launchers, including fractional damage values. Test direct and world impacts, allies, shielded targets, an empty blast, station contact, missed shots, two simultaneous rockets and radius upgrades. In a paid-impact fixture, a blast against three hostiles spends one cost. An unaffordable blast still deals damage.

### 6. Verify modding, multiplayer and restoration across all stages

Update the relevant codecs and authoring tools with each stage. Change the protocol and data format directly. Do not retain legacy readers, aliases or migration paths.

* **Modding.** Update [the validator](../../tools/validate_gameplay_data.py), [designer references](../../tools/game_data_designer/catalog.py), designer schemas, forms, rename handling and [validation](../../tools/game_data_designer/validation.py). Report invalid fields with file, owner and reference. Reject cycles through launches and hooks, incompatible targets, non-finite values and invalid slot counts. Test a new runtime and drone with unfamiliar IDs through creation, rename, export and game loading. Require executable plans for every bundled action.
* **Networking.** Update `ItemSnapshotCodec`, `AbilitySelectionCodec`, `GameplaySnapshotCodec`, `GameplayDeltaState`, `ProjectileEventCodec` and scanner summaries. Use predefined positional arrays, scalar values and numeric references. Only the host chooses blast recipients and advances effects. Validate source identity, revisions, deadlines and limits before applying a packet.
* **Restoration.** Preserve amplifier loadouts, item timers, ship charge, independent stack identities and progress, delayed caster attribution, cloud membership, fade timing and projectile impact configuration. Verify joining and restoring mid-effect without replaying costs, impacts or hooks. Allow duplicate behaviour definitions only where the stacking policy permits distinct instances.
* **Performance.** Reuse prepared arrays, flight pools and contact buffers. Avoid the allocating modifier replacement path in `StatsController` on each fade step. Bound nested effects and measure warmed-up ten-ship combat at 60 physics steps and 30 network ticks per second. Include overlapping clouds, stacked Infection, multiple impacts and late join.

Seed the development inventory with the amplifier, all six runtimes, eight consumables and five hazardous launchers. Leave the starter loadout unchanged apart from the abilities its equipment grants. Verify every source through the actual inventory and hotbar.

Run these checks during implementation, followed by the multiplayer and performance scenarios above.

```powershell
python tools/validate_gameplay_data.py
.\tools\game_data_designer\start.ps1 run --rm designer python -m unittest discover -s tools/game_data_designer/tests -v
dotnet test sMPGWM.sln --no-restore --verbosity minimal
git diff --check
```
