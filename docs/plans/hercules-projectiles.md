# Hercules projectiles and armor penetration

Implemented on 2026-12-16. The existing [hitscan design](../done/hitscan-combat-and-weapon-systems.md#14-future-projectile-boundary) provides the firing, damage and presentation boundaries. Plasma weapons and `game_data_designer` stay out of scope.

## 1. Resolve defenses per weapon

Look up base values by **both damage source and delivery type** when loading weapon definitions. Put the rules in `damage_sources.yml` under each source, keyed by delivery. Keep movement in `ProjectileDefinitions` and art in `WeaponPresentations`. The presentation, ammunition supply and archetype have no effect on damage.

| Damage source | Delivery | Shield damage multiplier | Base armor penetration | With a +5 point upgrade |
| --- | --- | ---: | ---: | ---: |
| physical | HitScan | 1.00 | 0% | 5% |
| physical | Projectile | 0.80 | 15% | 20% |
| laser | HitScan | 1.00 | 0% | 5% |

The physical entry in `damage_sources.yml` defines both delivery types.

```yaml
- Id: physical
  DisplayName: Physical Damage
  Description: "Physical projectiles trade shield damage for armor penetration."
  WeaponInteractions:
  - DeliveryType: HitScan
    ShieldDamageMultiplier: 1.0
    ArmorPenetrationPercent: 0
  - DeliveryType: Projectile
    ShieldDamageMultiplier: 0.8
    ArmorPenetrationPercent: 15
```

Use neutral values for damage without a weapon rule. Validate finite, positive shield multipliers and reject duplicate source and delivery pairs. Keep the existing damage source IDs. This lets a future weapon use different shield and armor behavior through data alone.

### A reusable stat

- Register `armor_penetration` as a signed, per-weapon stat in percentage points. All weapon types can receive an explicit bonus. A local upgrade affects only its own item. A ship-wide effect adds to each weapon's own baseline.
- Use flat bonuses. A relative increase gives a zero-penetration weapon no benefit and makes a negative value more negative. The pale-cyan shard offers `armor_penetration_flat` with +2 and +5 points at modifier tiers 1 and 2. Existing equipment tier rules apply, so Mk1 has no shard slots.
- Follow `EquipmentUpgradeRules` for preview and committed upgrades, then `StatsController`, `AbilityPreparer` and `WeaponValueResolver` for temporary effects. Update weapon revision invalidation, validation, stat bounds and the per-weapon UI. Preserve signed arithmetic for this stat only. Cap effective penetration at 100% after combining contributions. A negative value increases effective armor and leaves unarmored targets unaffected.
- Keep the shield multiplier separate. Show both values in item details and the effective penetration in the ship stat overview. Keep raw sustained DPS independent of the target.

### Damage at contact

Capture an immutable damage request with raw damage, shield multiplier and resolved penetration when the shot is accepted. Hitscan uses it immediately. A projectile carries it until contact, so equipment swaps and expiring buffs cannot change a shot in flight. Read the target's current defenses at contact.

1. If shield protection is unavailable, all raw damage reaches armor. Otherwise remove up to `raw × shieldMultiplier` shield points. A shield that absorbs the whole hit, including an exact break, leaves zero overflow.
2. On a partial shield break, compute `remainingRaw = raw − shieldLost / shieldMultiplier`. This applies the shield penalty only to the part spent on shields.
3. Use `effectiveArmor = max(0, armor) × (1 − penetrationPercent / 100)` for this hit. Apply the existing health curve `remainingRaw × 100 / (100 + effectiveArmor)`. The target's stored armor stays unchanged.

For example, Mk1 hitting 80 shield and 100 armor spends 100 of its 350 raw damage on shields. The remaining 250 meets 85 effective armor, dealing **135.14 health damage** before health limits. With 280 shield it breaks the shield exactly and deals zero health damage.

The current `alien_fighter` has 50 shield, 3 armor and 75 health. A full-strength Mk1 hit would deal 280.35 health damage before the health cap. Use a high-health test target for comparing penetration values because this enemy dies in one hit either way.

Share the shield calculation between ships and stations. Stations currently have zero armor. Preserve station protection, shield downtime, lethal protection and one shield-contact decision per hit.

## 2. Replace the heavy weapon data

- Replace all five mocks in `items/heavy_weapon.yml` with `hercules_mk1` through `hercules_mk5`. Use the supplied Mk1 fields, including `Archetype: Canon`, plus `Tier` and `ProjectileId`. Damage is **350, 400, 450, 500, 550**. Keep the other gameplay values fixed. A one-round magazine reloads in 500 ms during the one-second firing interval.
- Use one shared `heavy_canon_standard` projectile definition with `FirstHostileShipOrWorld` and `Discard`. Each round travels at 800 units/s until impact or expiry after 5,000 ms, covering up to 4,000 units before upgrades. Projectile weapons have no range cap. [Speed and lifetime upgrades](rocket-launcher.md#equipment-upgrades) apply to individual weapons.
- Resolve `ProjectileId` during catalogue loading. Require it for projectile weapons and reject it for hitscan. Update the weapon schemas, parser, compiler, bindings, development loadout, starting inventory and tests. Remove the mock references directly.

## 3. Simulate flight on the host

- Extend `WeaponSimulation` after authoritative movement. Use session-owned, preallocated arrays for live projectiles and pending contacts. Reserve capacity before committing ammunition, energy or cadence. Never recycle a live projectile to make space. Track peak use and failed reservations.
- At launch store shot identity, shooter identity and faction, world origin, velocity, launch tick, travel limit, presentation index and damage request. No live shooter node is required after launch.
- At 60 Hz sweep each previous-to-next segment using the reusable Godot collision query. Skip the shooter and live allies. Stop at the first hostile ship, wreck, asteroid or station. A miss expires silently. Resolve all contacts after firing admissions in a stable order so simultaneous trades and shield depletion remain deterministic.
- Preserve active flights across completed-step host restoration. Clear session state and presentation pools on teardown. Keep simulation storage independent of audiovisual capacity.

## 4. Synchronize and present

- Batch reliable, ordered launch and termination events at 30 Hz. Use bounded positional payloads with numeric references and the existing session, item and shot sequence identity. Include the event kind in deduplication. Bump the gameplay protocol checksum. Keep hitscan's existing short-lived event path.
- Launch carries tick, origin, velocity, travel limit, shooter reference, muzzle and profile. Termination carries tick, outcome, contact position, normal and shield contact. Straight flight needs no position stream. Derive visual position from elapsed simulation time, including on late arrival.
- Give joining or recovering peers a snapshot of active flights and a cutoff tick. Skip old muzzle flashes and audio. Clients run pooled visual dummies with no collision or damage. Release on host termination or visual expiry. A late confirmed impact can still play once after the dummy expires.
- Add the `heavy_canon_standard` presentation with an 11-frame projectile loop (32×32 pixels per frame at 25 FPS), four-frame muzzle flash and firing WAV. Refresh the WAV import that still references `shooting_heavy_gun_standard`. Bake the supplied impact GIF into a 19-frame atlas at 25 FPS. Play one impact per confirmed contact and the existing shield arc only when the host reports protection. Validate a projectile visual or hitscan tracer according to delivery.

## 5. Verify

- Fire Vulcan and Hercules together using the development loadout. Verify instant and delayed damage separately, with and without a local upgrade. Test temporary modifier removal in flight, exact shield break, overflow, disabled shields, zero armor, signed penetration and the 100% cap.
- Exercise moving targets, a thin obstacle, first contact, lifetime expiry, simultaneous lethal hits, shooter removal, pool saturation, reuse and host restoration.
- Test duplicate and delayed messages, loss, reordering, late join and recovery. Confirm a single impact and no repeated muzzle or audio. Verify authoritative damage even with exhausted visual pools.
- Measure five and ten players at 60 Hz physics and 30 Hz publication. Ten ships with nine slots each can launch 30 heavy shots together. Include upgraded firing rates, staggered flights and mixed hitscan fire. Record allocations, pool peaks, drops, packet size, reliable backlog and tick timing.

## Verification results

- The Godot tests cover mixed Vulcan and Hercules fire, swept contact with a thin target, loss of the shooter, a fractional last step, restoration, and a full 512-slot simulation pool. Five and ten ships each firing three upgraded heavy weapons at two shots per second can have 150 and 300 concurrent projectiles. The tests check for zero managed allocations after warmup and zero failed reservations.
- The presentation and codec tests cover synchronized bursts at both scales. The presentation pool holds 320 heavy projectiles. A launch packet holds up to 17 events in 1,147 bytes, and a termination packet holds up to 21 events in 1,180 bytes.
- A two-process headless ENet check used the development primary group. The client received seven launches, seven expirations, three snapshots of active flight and one shield impact. The impact tick and position matched the host. The client simulated zero gameplay projectiles and reported zero queue or dummy drops.
- Recovery discards effects through the baseline tick. An impact coinciding with a teleport can lose its visual when that recovery replaces the scene state. Authoritative damage still survives. Steam transport, live five- and ten-player sessions, and sustained network timing remain unmeasured.
