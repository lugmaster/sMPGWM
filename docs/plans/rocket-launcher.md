# Medium rocket launcher

Implemented on 2026-12-17. The development loadout includes one launcher of each tier. To try one, equip it from cargo in two available weapon slots and assign it to a firing group. Select a hostile ship or an active station and fire toward it. Clear the selection to fire straight.

## Data model

Use the existing `Projectile` delivery and `Ammunition` supply. Each launcher owns its cadence, magazine, reload, mass and passive energy draw. Supply is a self-reloading magazine. There is no separate inventory of rounds. Only hitscan weapons specify `Range`. Projectile weapons use `MaxLifetimeMs` to determine when a miss expires.

Each launcher fires the matching rocket tier. All five tiers share the `rocket_standard` presentation and a two-second reload. Their sustained raw damage against one target matches Plasma at the same tier.

| Launcher | Projectile | Blast damage | Raw DPS |
| --- | --- | ---: | ---: |
| Mk1 | `rocket_mk1` | 120 | 60 |
| Mk2 | `rocket_mk2` | 190 | 95 |
| Mk3 | `rocket_mk3` | 276 | 138 |
| Mk4 | `rocket_mk4` | 378 | 189 |
| Mk5 | `rocket_mk5` | 496 | 248 |

In `items/medium_weapon.yml` the item points at a reusable projectile and a presentation.

```yaml
- Id: rocket_launcher_mk1
  DisplayName: Rocket Launcher Mk1
  Tier: 1
  CategoryId: medium_weapon
  Description: "Fires a rocket that follows a selected target and explodes on impact."
  Mass: 5
  Archetype: RocketLauncher
  DeliveryType: Projectile
  ProjectileId: rocket_mk1
  PresentationId: rocket_standard
  AttackSpeed: 1
  EnergyConsumption: 5
  Supply:
    Mode: Ammunition
    AmmoCapacity: 1
    ReloadDuration: 2000
```

In `projectile_definitions.yml` guidance and area damage are independent optional blocks.

```yaml
- Id: rocket_mk1
  DisplayName: Rocket Mk1
  Description: "A guided rocket with a physical blast."
  Speed: 750
  MaxLifetimeMs: 3000
  Collision: FirstHostileShipOrWorld
  ExpireWithoutImpact: Discard
  Guidance:
    TurnRateDegreesPerSecond: 90
    BreakAngleDegrees: 60
  AreaDamage:
    DamageSource: physical
    Damage: 120
    Radius: 100
```

Give damage exactly one owner. A weapon referencing an area projectile omits both damage fields. Direct-hit weapons such as Hercules and hitscan weapons keep both fields on the item. Resolve the pair at catalogue load so existing upgrades, damage previews and DPS calculations use the same weapon values. Capture the effective damage at launch. Each target applies its own defenses.

For a future plasma rocket, define a new projectile with `AreaDamage.DamageSource: plasma`, add a `Projectile` interaction to the plasma row in `damage_sources.yml` for the desired shield and hull multipliers, and point a launcher at it. The existing plasma rule applies only to hitscan. The same projectile can serve any weapon size.

## Equipment upgrades

The existing damage, attack speed, ammunition, reload, mass and passive energy modifiers apply to the launcher. Projectile modifiers affect only the upgraded weapon. Hercules rounds support speed and maximum lifetime. Rockets also support guidance and blast radius. Ability projectiles keep their own values.

| Stat | Pale-Cyan Shard T1 / T2 | Stardust (+3% / +5%) |
| --- | --- | --- |
| Projectile speed | +50 / +100 units/s | Orange |
| Maximum lifetime | +100 / +200 ms | Yellow |
| Projectile mobility | — | Orange |
| Blast radius | +5 / +10 units | Red |

One Increased Projectile Mobility modifier raises turn rate and lock break angle by the same percentage. At tier 1, the base rocket turns at 92.7 degrees/s and keeps its lock up to 61.8 degrees. Lock break angle caps at 180 degrees.

## Host simulation

1. Sample the selection with fire input. Send a numeric reference and validate it against the shooter's sensors on the host. A living hostile ship or a selectable station can be tracked. Preserve current station attack rules. Reject invalid selections by firing straight ahead.
2. Launch along the firing direction. Each physics step, steer toward the original target by the effective turn rate, initially up to 1.5 degrees per step at 60 Hz. Keep speed constant and sweep the full segment. Exceeding the lock break angle (60 degrees before upgrades), losing the target or a movement discontinuity breaks the lock for good. A missed rocket continues straight. There is no retargeting or teleport ability.
3. Stop at the first contact, including world obstacles. Apply one full-strength blast centered on the contact to each overlapping hostile ship and damageable station. Include the direct target exactly once, skip the shooter and allied ships, and resolve after all shots for the tick have been admitted. A base rocket expires silently after three seconds, covering 2,250 units of flight. Speed upgrades increase distance traveled in the same time. Lifetime upgrades keep the rocket in flight longer.

## Presentation and verification

The [rocket presentation](../../sMPGWM.Game/assets/game_data/entities/weapon_presentations.yml) uses the supplied 16-frame strip at 25 FPS, the launcher sound and the existing heavy cannon muzzle flash. The sprite offset aligns its nose with the collision point. `ImpactExplosionId: explosion_cremation` plays the explosion catalogue's sound and animation once per confirmed impact. The texture contains 60 frames in a single row. At 60 FPS the main flash starts about 0.23 seconds after contact and the smoke clears after one second.

The fire command carries a positive ship index, a negative station ID or zero for no target. Movement snapshots omit that selection. Every four physics steps the host sends an update for each projectile that turned during the interval. Peers update the matching sprite in place. Restoration and late join use the current segment and remaining duration. The gameplay protocol is `22:guided-projectiles`.

The Godot tests cover pursuit, a lateral boost that breaks lock, straight flight, station targeting, hull overlap, world contacts, reload, expiry, restoration and presentation. Ten simultaneous guided launches repeated over 360 measured physics steps after warmup recorded zero managed allocations and zero rejected launches in the host weapon simulation. Packet tests cover selection and correction delivery. Live Steam sessions and balance still need playtesting.
