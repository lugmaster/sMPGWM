# Plasma Mk1–Mk5 and shield damage upgrades

Plasma Mk1–Mk5 replace the five medium weapon placeholders. Each consumes two slots and fires energy-powered hitscan shots. Plasma deals **25% more damage to shields and 25% less damage to hulls**, with zero base armor penetration.

## What happens when the shield breaks?

Plasma uses the [Hercules shield calculation](hercules-projectiles.md#1-resolve-defenses-per-weapon). An unmodified Mk1 shot removes up to **18.75 shield points**. An exact break deals zero health damage. The `plasma` entry in [damage_sources.yml](../../sMPGWM.Game/assets/game_data/entities/damage_sources.yml) defines its hitscan interaction.

```yaml
WeaponInteractions:
- DeliveryType: HitScan
  ShieldDamageMultiplier: 1.25
  HullDamageMultiplier: 0.75
  ArmorPenetrationPercent: 0
```

The hull multiplier applies once to damage remaining after shields on ships and stations. With shields down or unpowered, the full 15 raw damage enters the hull calculation. Penetration upgrades reduce effective armor. The 0.75 multiplier still applies at zero armor, so an unarmored target takes 11.25 damage.

Suppose a Plasma Mk1 hits an alien fighter with **10 shield, 3 armor and 75 health**.

1. Breaking the shield costs `10 / 1.25 = 8` raw damage.
2. The shot has `15 − 8 = 7` raw damage left.
3. The hull penalty leaves `7 × 0.75 = 5.25` damage before armor.
4. Armor reduces that to `5.25 × 100 / (100 + 3) ≈ 5.10` health damage. The fighter has **0 shield and 69.90 health** left.

The next hit while shields are down deals `15 × 0.75 × 100 / 103 ≈ 10.92` health damage. Applying the penalty to overflow avoids giving the entire shot a shield bonus when only a sliver of shield remains.

## Tier progression

Mk1 matches two Laser Mk1s in raw DPS and firing energy per second. Higher tiers stay within 2% of two same-tier lasers in raw DPS. Plasma trades the lasers' longer range for faster shield removal.

| Item | Damage | Shots/s | Raw DPS | Shield DPS | Firing energy/s | Two lasers, raw DPS |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| `plasma_mk1` | 15 | 4 | 60 | 75 | 20 | 60 |
| `plasma_mk2` | 19 | 5 | 95 | 118.75 | 25 | 96 |
| `plasma_mk3` | 23 | 6 | 138 | 172.5 | 30 | 140 |
| `plasma_mk4` | 27 | 7 | 189 | 236.25 | 35 | 192 |
| `plasma_mk5` | 31 | 8 | 248 | 310 | 40 | 252 |

All [five tiers](../../sMPGWM.Game/assets/game_data/entities/items/medium_weapon.yml) have 800 range, 5 mass, 5 passive energy/s and 5 energy per shot. Mk1 draws 25 energy/s while continuously firing. The development inventory contains all five tiers. Neither preset equips plasma by default.

## Reusable shield damage modifier

The pale-cyan shard offers `shield_damage_flat` for the `shield_damage` stat. It adds 2 or 5 percentage points to any eligible weapon. A +5 bonus makes plasma 130%, laser and Vulcan 105%, and Hercules 85%. Mk1 gets its native bonus without a shard slot.

`EquipmentUpgradeRules` applies item upgrades locally. Ship-wide effects pass through `AbilityPreparer`, `StatsController` and `WeaponValueResolver`. Each shot captures both damage multipliers in `DamageRequest` at firing. A projectile keeps the bonus if an effect expires in flight. Both multipliers must be finite and positive.

Item details, upgrade previews and the ship overview show shield and hull damage separately. Sustained DPS uses raw damage. During playtesting, compare the shard with `weapon_damage_flat`, which can outperform the shield bonus on low-damage weapons.

## Presentation and verification

The `plasma_standard` profile in `weapon_presentations.yml` uses the existing hitscan shot events, pooled visuals and host-confirmed shield arc.

| Effect | Asset under `sMPGWM.Game/assets/` | Setup |
| --- | --- | --- |
| Impact | `vfx/impacts/metal_impact_plasma_standard/metall_impact_plasma_standard.png` | Five 32×32 frames at 40 FPS, one-shot `impact` |
| Muzzle | `vfx/muzzle_flashes/muzzle_plasma_standard/muzzle_plasma_standard.png` | Four 16×16 frames at 40 FPS, one-shot `flash` |
| Tracer | `vfx/tracers/tracer_plasma_standard/tracer_plasma_standard.png` | 32×16 sprite, 80 ms travel |
| Sound | `audio/sound_effects/shooting_plasma_standard/shooting_plasma_stanard.wav` | Shared pool of 24 positional voices |

- The damage tests cover ships and stations, disabled shields, overflow and unarmored hulls. Four Mk1 hits spaced 15 ticks apart consume the fighter's initial 50 shield plus 25 regenerated. A relative tolerance of `1e-14` at shield break prevents floating-point residue from delaying downtime.
- The mixed weapon test fires plasma and Vulcan hitscan shots alongside a Hercules projectile. Separate tests check replication, energy budgets, upgrades, temporary effects and projectile damage after an effect expires.
- A two-second headless burst simulates ten players with four Mk5s each. The 640 shots peak at 40 muzzle flashes, 40 tracers and 80 impacts, with no visual drops or managed allocations in the measured loop. The shared audio pool skips 448 overlapping sound requests in this accelerated test. Live audio mixing and Steam multiplayer still need playtesting.
