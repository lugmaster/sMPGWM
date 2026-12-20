# Ability visuals and sounds

The bundled game defines **19 abilities**. **7 lack a sound** and **4 have no dedicated world visual** across their bundled sources. Disruptive Explosion has separate launch and detonation sounds, Purge alternates two casting sounds, six drones share servo sounds, and five kits cycle through three clips. HUD icons, targeting previews, generic hit flashes and changes to resource bars are excluded from those counts.

## What to look for first

1. **Electric arcs on disrupted ships** would make the duration of the debuff visible. **Infection spores** also cover Hazardous Rockets.
2. **Blinking charge, expanding shockwave, looping cloud** make the delayed blast and dangerous areas readable. All three area abilities have a 200-unit radius. Look for effects with a clear outer edge and transparent centre.
3. **Tintable rings, sparks and a shield shell** can cover healing, cleanses, power changes and shield abilities. Look for a short burst and a quieter seamless loop that can follow a moving ship.

The tables are a shopping list. Entries describe missing cues or suggested upgrades. A dash means the ability is instantaneous. A sound can be a short cue even when the visual loops.

## Consumables

The six [drone swarms](../sMPGWM.Game/Scripts/VfxSystem/DroneSwarm.cs) fly to the target, weave across its hull and fire mini lasers with glowing impacts. Salvage uses pale gold, repair green, shield blue, battery yellow, disruption dark violet and sabotage dark orange. Positional servo clips repeat while the drones are active.

All five [kits](../sMPGWM.Game/Scripts/VfxSystem/KitEffectPool.cs) send particles upward from the user's ship. Health uses green, shield blue, energy yellow, weapon red and mining purple. Each audible use plays one [kit sound](../sMPGWM.Game/assets/audio/sound_effects/kits/) in sequence. These cues belong to the consumable, so a deflector activating Shield Recharge still needs a separate cue.

## Psionic runtimes

[Disruptive Explosion](../sMPGWM.Game/Scripts/VfxSystem/DisruptiveExplosionPresentation.cs) launches an orb from a storm above the ship. Click anywhere within the grey range ring, including empty space. The orb stops at that point. Reactivating the skill detonates the orb at its current position, including in flight. Otherwise it detonates five seconds after launch. The blast affects eligible ships inside the radius at detonation, when the cooldown begins.

The [Tempest](../sMPGWM.Game/assets/vfx/projectiles/projectile_emp_ball/Tempest.png) animation keeps the orb readable as it travels and hovers. Rotated [lightning pulses](../sMPGWM.Game/assets/vfx/pulses/lightning_pulse.png) and [spark bursts](../sMPGWM.Game/assets/vfx/bursts/spark_burst.png) give each stage a different silhouette. A [shader](../sMPGWM.Game/assets/shaders/disruptive_explosion.gdshader) animates the vapour and draws a continuous electric ring at the configured radius. GPU particles scatter individual bolts at different speeds, so the ring stays readable even when the bolts disperse.

[Purge](../sMPGWM.Game/Scripts/VfxSystem/PurgePresentation.cs) removes every buff and debuff applied through a [psionic runtime](../sMPGWM.Game/assets/game_data/entities/items/psionic_runtime.yml). It clears disruption from an orb, removes runtime Infection stacks, disarms runtime charges and clears Energy Storage Malfunction. Disruption from a drone and Infection stacks from weapon-fired rockets remain. An active Psionic Drain cloud can reapply its effect.

The `Targets` list for `purge` in [ability_definitions.yml](../sMPGWM.Game/assets/game_data/entities/ability_definitions.yml) allows self, allies and neutral ships. A clean target still gets the sparkle and sound, and the caster still pays 10 energy and starts a three-second cooldown.

The HUD groups each effect by source category, with a separate icon, timer and count for each group. The letters R, E, C and W identify runtime, equipment, consumable and weapon effects. Hovering over an icon shows the full source name. The ability's [stacking policy](../tools/game_data_designer/README.md#configure-buff-and-debuff-stacks) controls repeated applications within a group.

Infection allows five independently timed stacks per source category. Across all categories, Infection can reduce normal speed, afterburner speed and energy production by up to 25% each, and maximum health by up to 20%.

Psionic Drain has a basic area marker. Infection and Delayed Explosion still need ability-specific visuals and sounds.

| Ability | On use or impact | Lasting visual | Sound |
|---|---|---|---|
| Disruptive Explosion | Storm cloud, hovering orb and blue 200-unit discharge | Consider showing arcs on disrupted ships for 1.5 s | [Cast](../sMPGWM.Game/assets/audio/sound_effects/runtimes/disruptive_explosion/casting/weapon_emp_002.wav) and [detonation](../sMPGWM.Game/assets/audio/sound_effects/runtimes/disruptive_explosion/explosion/explosion_large_002.wav) |
| Purge | [Blue sparkle](../sMPGWM.Game/assets/vfx/sparkle/blue_sparkle.png) follows the target | — | Alternates the two [casting clips](../sMPGWM.Game/assets/audio/sound_effects/runtimes/casting_common/) at the target |
| Infection | Spore burst | Contamination on the hull for 5 s per stack, up to 5 stacks per source category | Corrosive hiss |
| Delayed Explosion | Attach a charge, then detonate in a 200-unit radius only on natural expiry | Blinking fuse on the carrier for 2 s per charge | Arming tick and blast. Existing explosion audio could cover the blast |
| Psionic Drain | Field opening at the chosen point | A static purple circle already marks the 200-unit radius. Add a 5 s swirling cloud and a drain effect on affected ships that fades over 1 s after coverage ends | Low psychic pulse |

## Equipment and other abilities

| Ability / source | On use | Lasting visual | Sound |
|---|---|---|---|
| Shield Recharge / both deflectors | Shield refill ripple | — | Capacitor surge |
| Cloak / Cloaking Device | Phase out and back in | Transparency and hostile concealment already work. Optional shimmer for friendly observers only | Cloak and decloak |
| Shield Block / Shield Blocker | Shield snap | Cyan ship tint already works. A 0.3 s shell could cover activation and duration together | Sharp deflection |
| Short-Range Teleport / Short Range Teleporter | Departure and arrival bursts. The existing destination outline is a preview | — | Spatial snap |
| Death Fail Safe / no bundled provider | Arm, then flash if a lethal hit consumes it | Protective mark for up to 20 s | Arm and rescue chimes |

## Weapons and tools

All **31 light, medium and heavy weapons**, the laser turret and the enemy laser have a muzzle effect, tracer or projectile, impact visual and firing sound.

| Group | Remaining gaps |
|---|---|
| Vulcan, lasers including Prototype, plasma, Hercules, turret and enemy laser | No separate impact audio. Metal hits and the shared shield flash could use short, quiet hit sounds if desired. |
| Standard and Hazardous Rocket Launchers | Both use the same rocket and explosion with audio. Reuse Infection on affected ships. A toxic trail or burst would distinguish the hazardous variant before the debuff appears. |
| Mining and repairing lasers | Blue and green shader beams exist. The shared tool profile has no pulse sound. Look for a cutting buzz and a softer repair pulse. |

The laser turret uses [gun_tower.png](../sMPGWM.Game/assets/mocks/gun_tower.png) from the mock art folder. The 31 weapon items use category icons in inventory. Light and medium weapons share the same rifle icon. These are optional art upgrades. All 19 abilities and 12 status definitions have HUD icons.

## Already in the project

These files have no current gameplay bindings. Preview them before sourcing more art.

| Candidate | Possible use |
|---|---|
| [Blue drop](../sMPGWM.Game/assets/vfx/drops/blue_drop.png) | Disruption, recharge, energy |
| [Green burst](../sMPGWM.Game/assets/vfx/bursts/green_burst.png), [green sparkle](../sMPGWM.Game/assets/vfx/sparkle/green_sparkle.png), [green strike](../sMPGWM.Game/assets/vfx/stirkes/green_strike.png) | Repair, revive, cleanse |
| [Green glob](../sMPGWM.Game/assets/vfx/projectiles/projectile_green_glob/projectile_green_glob.png), [gray smoke](../sMPGWM.Game/assets/vfx/smokes/gray_smoke.png) | Infection, venting |
| [Uppercut explosion](../sMPGWM.Game/assets/vfx/explosions/explosion_uppercut.png), [burst_standard.wav](../sMPGWM.Game/assets/audio/sound_effects/burst_standard.wav) | Detonation or activation burst |

The audit follows the [bundled definitions](../sMPGWM.Game/assets/game_data/entities/) through [ability execution](../sMPGWM.Game/Scripts/AbilitySystem/AbilityRuntime.cs), [area drawing](../sMPGWM.Game/Scripts/AbilitySystem/AreaOverlay.cs), [ship defenses](../sMPGWM.Game/Scripts/ShipSystem/ShipPresentation.cs) and [shot playback](../sMPGWM.Game/Scripts/VfxSystem/ShotPresentationController.cs). Asset suggestions are separate from implementation. Most abilities still need playback hooks once assets are chosen.
