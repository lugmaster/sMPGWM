# High-tech equipment, weapons and tools

## Equipment

Every player ship has two permanent weapon mounts and two permanent high-tech slots. Keep primary and secondary fire groups for weapons. Keep the muzzle and beam origins from ship presentations. Enemy definitions retain their own weapon.

| Mount | Standard | With heavy weapon upgrade |
|---|---|---|
| `weapon_1` | Light or medium | Light or medium |
| `weapon_2` | Light | Light, medium or heavy |

This allows two medium weapons or medium plus heavy with the upgrade. Two heavies never fit. Remove weapon fixtures, their weighted costs, capacity modifiers and all installation checks. Preserve weapon upgrades on weapons.

Use `hightech_slot` for both high-tech positions. Require two different module types. Show both slots together with distinct styling and icons on the existing equipment panel and keep the `modules` tab category.

## Tool fixture and hotbar

The basic fixture provides **5** shared positions and the advanced fixture **9**. Each laser and each equipped consumable type uses one. Show a dedicated Mining Laser cell and a dedicated Repair Laser cell alongside the shared capacity counter and consumable cells. With both lasers a basic fixture has room for three consumables. With neither it has room for five. Enforce one laser of each kind.

Equipping a consumable selects its type. Stacks stay in cargo. Use one unit only on successful activation. At zero stock keep the selection and shortcut disabled until resupply. Unequipping a type frees capacity without moving cargo.

Give the hotbar ten columns and a second row on demand, with an absolute limit of 20. Support equipment abilities, active high-tech modules, equipped consumables and both lasers. Retain the shield generator ability. Keep the layout independent of fixture capacity. Remove the F switch and tool fire groups. Both lasers toggle independently and can run alongside weapons. Charge installed draw once and add active demand for each running laser.

## Modules

Each item has mass and passive energy consumption. Adjust module stats, activation costs and cooldowns in `entities/items/hightech_slot.yml`. Set each reusable runtime's cost and cooldown in `entities/items/psionic_runtime.yml`. Abilities reference targeting profiles and effects in `entities/ability_definitions.yml`.

| Item | Mass | Energy/s | Activation | Cooldown | Effect |
|---|---:|---:|---:|---:|---|
| `cloaking_device` | 15 | 5 | 20 | 6 s after exit | Additional 40 energy/s while cloaked |
| `shield_blocker` | 12 | 5 | 20 | 4 s | 70% reduction for 300 ms |
| `armore_reinforcement` | 90 | 0 | | | +5 armor and +20% armor rating |
| `psionic_amplifier` | 15 | 5 | Per runtime | Per runtime | Three slots for distinct reusable psionic skills |
| `energy_balancer` | 20 | 5 | | | +20 storage and +10% storage, +10 production and +10% production |
| `heavy_weapon_upgrade` | 30 | 8 | | | Raises the second mount to heavy |
| `short_range_teleporter` | 20 | 5 | 35 | 8 s | Jump up to 450 world units |

Apply flat bonuses before percentages using the existing stat calculation. Increasing capacity does not refill the battery. Recalculate production and demand immediately when the loadout changes.

### Cloaking

- Toggle cloak off manually or exit on an accepted attack, tool use, landing, another ability (including consumables), zero battery or sufficient damage. Begin cooldown on every exit. Stop running lasers on entry. Failed actions leave cloak intact.
- Suppress the shield and set it to zero. Keep installed energy draw. Prevent protection and recharge while cloaked. On exit begin normal recharge from zero with no downtime. Use normal reactor demand so an efficient build can sustain cloak indefinitely.
- Count actual health lost after defenses over a rolling 500 ms. At 10% or more of current maximum health, uncloak. The `[cloak]` section of `config.cfg` sets `damage_percent = 10` and `damage_window_ms = 500`. At 60 Hz the default window holds the latest 30 physics steps. Reset history between activations.
- The owner and allies see the ship at 40% opacity and retain support targeting. Hostiles lose selection, scans and missile guidance. In-flight missiles continue unguided. Collision, direct hits and explosions still work.
- Show hostiles an untargetable radar sample for 200 ms every two seconds within detection range. Agents may turn toward a sample. After two stationary samples allow blind fire at the last known position. Movement resets detection. Never aim at a moving cloaked ship using its live position.

### Blocking and teleporting

Require an operational shield to begin a block. Multiply incoming damage by 0.30 before the shield and armor calculations for 18 physics steps, including hull overflow and subsequent hits after the shield breaks.

Preview teleport range and destination under the mouse. Allow crossing obstacles. Validate a finite point in range and check the whole ship footprint against ships, stations and world obstacles, including asteroid readiness. Recheck on the host. Preserve velocity and facing using the existing teleport and movement reset. Cancel or reject invalid destinations without charging energy or cooldown.

## Implementation order

1. Replace the equipment policies, bundled items, schemas, loadouts, modifier eligibility and stat previews together. Update the Game Data Designer. Return incompatible equipment to cargo atomically, dropping excess consumable selections first when shrinking a fixture. Reject a change that would lose equipment.
2. Connect equipment, inventory and the hotbar. Replicate equipped consumable types, validate ownership and capacity on the host, and reject stale edits. Stop lasers on removal, loss of control, power failure, docking and death. Keep shortcuts stable across reorders. Use 1 through 0 and Shift plus 1 through 0, with communications taking priority. Reveal both rows while editing.
3. Extend the existing player ability path for atomic energy costs and world-point targets. Resolve equipment changes before commands. Commit energy, cooldown and effects together. Preserve cooldowns across item swaps.
4. Integrate cloak, block and teleport into the 60 Hz simulation. Keep sensor visibility separate from collision. Use bounded buffers for damage history and radar samples. Update the 30 Hz protocol, snapshots, deltas and session restoration with positional arrays, scalar values and numeric references. Replace obsolete formats directly.
5. Test mount combinations and downgrades, capacity and uniqueness, resupply, simultaneous beams and weapons, both hotbar rows, invalid casts, damage window boundaries, radar and AI behavior, missile locks, blocked teleport destinations and multiplayer restoration. Exercise the game data tooling and run the repository test runner. Check host and peer behavior under ten-player load.
