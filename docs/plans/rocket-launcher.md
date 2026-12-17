# Medium rocket launcher

The development inventory includes five standard and five hazardous launchers. To try one, equip it from cargo in two available weapon slots and assign it to a firing group. Select a hostile ship or an active station and fire toward it. Clear the selection to fire straight.

## Data model

Use the existing `Projectile` delivery and `Ammunition` supply. Each launcher owns its cadence, magazine, reload, mass and passive energy draw. Supply is a self-reloading magazine. There is no separate inventory of rounds. Only hitscan weapons specify `Range`. Projectile weapons use `MaxLifetimeMs` to determine when a miss expires.

All ten launchers share the `guided_rocket` flight, `rocket_standard` presentation, 100-unit blast radius and two-second reload. Hazardous launchers deal 75% of their standard tier's base damage and add one Infection stack per surviving eligible hostile in the blast.

| Tier | Standard damage | Standard raw DPS | Hazardous damage | Hazardous raw DPS |
| --- | ---: | ---: | ---: | ---: |
| Mk1 | 120 | 60 | 90 | 45 |
| Mk2 | 190 | 95 | 142.5 | 71.25 |
| Mk3 | 276 | 138 | 207 | 103.5 |
| Mk4 | 378 | 189 | 283.5 | 141.75 |
| Mk5 | 496 | 248 | 372 | 186 |

In `items/medium_weapon.yml` each launcher selects a projectile and a presentation. Damage and damage source belong to the weapon.

```yaml
- Id: hazardous_rocket_launcher_mk2
  DisplayName: Hazardous Rocket Launcher Mk2
  Tier: 2
  CategoryId: medium_weapon
  Description: "Fires a guided rocket that infects hostile ships in the blast."
  Mass: 5
  Archetype: RocketLauncher
  DeliveryType: Projectile
  Targets: [Enemy]
  AffectedTargets: [Enemy]
  ProjectileId: hazardous_rocket
  PresentationId: rocket_standard
  DamageSource: physical
  Damage: 142.5
  AttackSpeed: 1
  EnergyConsumption: 5
  Supply:
    Mode: Ammunition
    AmmoCapacity: 1
    ReloadDuration: 2000
```

In `projectile_definitions.yml` a flight can be reused by any number of projectile definitions.

```yaml
Flights:
  - Id: guided_rocket
    Speed: 750
    MaxLifetimeMs: 3000
    Collision: FirstTargetShipOrWorld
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

`Targets` controls which ships the rocket can track and hit directly. `AffectedTargets` controls collateral damage and impact abilities on other ships in the blast. For example, an enemy-only rocket with `AffectedTargets: [Allied, Enemy]` also damages nearby allies. Add `Self` to include the shooter or use `[]` to disable collateral effects on ships. The direct hit counts once even when both lists include its category.

Omit `BlastRadius` on the projectile and `AffectedTargets` on the weapon for direct impacts such as Hercules. For a plasma launcher, set `DamageSource: plasma` on the weapon and add a `Projectile` interaction to the plasma row in `damage_sources.yml`. Each target applies its own defenses to the damage captured at launch.

Impact entries execute in YAML order after physical damage. Only the original shooter can pay an energy cost, once per entry for the entire blast and only when at least one recipient accepts the effect. Free effects retain the launch faction even when the shooter has left. Distinct flights can each apply the same effect independently. Radius upgrades affect both damage and ability coverage. Stations receive physical damage only.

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
2. Launch along the firing direction. Each physics step, steer toward the original target by the effective turn rate, initially up to 1.5 degrees per step at 60 Hz. Keep speed constant and sweep the full segment. Exceeding the lock break angle (60 degrees before upgrades), losing the target or a movement discontinuity breaks the lock for good. After a lock breaks, even if the target returns from a teleport, the rocket continues straight.
3. Stop at the first contact, including world obstacles. Apply one full-strength blast centered on the contact to each overlapping hostile ship and damageable station. Include the direct target exactly once, skip the shooter and allied ships, and resolve after all shots for the tick have been admitted. A base rocket expires silently after three seconds, covering 2,250 units of flight. Speed upgrades increase distance traveled in the same time. Lifetime upgrades keep the rocket in flight longer.

## Presentation and verification

The [rocket presentation](../../sMPGWM.Game/assets/game_data/entities/weapon_presentations.yml) uses the supplied 16-frame strip at 25 FPS, the launcher sound and the existing heavy cannon muzzle flash. The sprite offset aligns its nose with the collision point. `ImpactExplosionId: explosion_cremation` plays the explosion catalogue's sound and animation once per confirmed impact. The texture contains 60 frames in a single row. At 60 FPS the main flash starts about 0.23 seconds after contact and the smoke clears after one second.

The fire command carries a positive ship index, a negative station ID or zero for no target. Movement snapshots omit that selection. Every four physics steps the host sends an update for each projectile that turned during the interval. Peers update the matching sprite in place. Restoration and late join use the current segment and remaining duration. Ability-launched projectiles use the same event stream. The high bit of the source field distinguishes a unique activation identity from a weapon identity.

The Godot tests cover pursuit, a lateral boost that breaks lock, straight flight, station targeting, hull overlap, world contacts, paid and free impact abilities, reload, expiry, restoration and presentation.
