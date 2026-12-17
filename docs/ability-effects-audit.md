# Ability visuals and sounds

The bundled game defines **19 abilities**. **18 lack a sound**. Disruptive Explosion uses the plasma firing sound. **15 have no dedicated world visual**. The other four have partial coverage described below. HUD icons, targeting previews, generic hit flashes and changes to resource bars are excluded from those counts.

## What to look for first

1. **Electric arcs and a circular EMP wave** cover both Disrupter Drone and Disruptive Explosion. **Infection spores** also cover Hazardous Rockets.
2. **Blinking charge, expanding shockwave, looping cloud** make the delayed blast and dangerous areas readable. All three area abilities have a 200-unit radius. Look for effects with a clear outer edge and transparent centre.
3. **Tintable rings, sparks and a shield shell** can cover healing, cleanses, power changes and shield abilities. Look for a short burst and a quieter seamless loop that can follow a moving ship.

The tables are a shopping list. Entries describe missing cues or suggested upgrades. A dash means the ability is instantaneous. A sound can be a short cue even when the visual loops.

## Consumables

All eight lack a use visual and a sound. All six timed abilities also lack persistent visuals.

| Item / ability | On use | Lasting visual on target | Sound |
|---|---|---|---|
| Salvage Drones | Reconstruction sweep over the wreck | — | Reboot sequence |
| Repair Drone / Raise Health | Green repair sparks | — | Repair chime |
| Shield Stabilizing Drone / Shield Capacity Boost | Expanding shield ring | Thin shield halo for 30 s | Shield power-up |
| Disrupter Drone / Disrupt | Electrical strike | Arcs across the hull for 1.5 s | Electric crack |
| Sabotage Drone / Energy Production Penalty | Collapsing power pulse | Dimming sparks for 2.5 s | Power-down sputter |
| Battery Drones / Energy Production Surge | Bright charging pulse | Reactor glow for 2.5 s | Rising charge |
| Weapon Kit / Overheating | Weapon flare | Hot barrels for 5 s, then venting smoke for 2.5 s while Overheated | Spin-up, then vent hiss |
| Mining Kit / Mining Efficiency Boost | Mineral glint | Subtle tool shimmer for 10 s | Calibration chirp |

## Psionic runtimes

All six still need work. Disruptive Explosion has a shared launch sound and projectile visuals. Psionic Drain has a basic area marker. The other four have no ability-specific visuals or sounds.

| Ability | On use or impact | Lasting visual | Sound |
|---|---|---|---|
| Disruptive Explosion | Add a 200-unit EMP wave. The current `emp_ball` uses a cannon muzzle, plasma tracer and small plasma impact | Reuse Disrupt arcs on affected ships for 1.5 s | Plasma launch exists. Add EMP discharge at impact |
| Remove Disrupted | Cleanse sweep and energy pulse, even if already clear | — | Electronic restart |
| Infection | Spore burst | Contamination on the hull for 5 s per stack, up to 5 stacks | Corrosive hiss |
| Remove Infection | Spores dispersing | — | Purge chime |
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

All **31 light, medium and heavy weapons**, the laser turret and the enemy laser have a muzzle effect, tracer or projectile, impact visual and firing sound. All 25 distinct paths in the weapon, tool, explosion and sound catalogues resolve on disk.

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
| [Lightning pulse](../sMPGWM.Game/assets/vfx/pulses/lightning_pulse.png), [blue drop](../sMPGWM.Game/assets/vfx/drops/blue_drop.png), [blue sparkle](../sMPGWM.Game/assets/vfx/sparkle/blue_sparkle.png) | Disruption, recharge, energy |
| [Green burst](../sMPGWM.Game/assets/vfx/bursts/green_burst.png), [green sparkle](../sMPGWM.Game/assets/vfx/sparkle/green_sparkle.png), [green strike](../sMPGWM.Game/assets/vfx/stirkes/green_strike.png) | Repair, revive, cleanse |
| [Green glob](../sMPGWM.Game/assets/vfx/projectiles/projectile_green_glob/projectile_green_glob.png), [gray smoke](../sMPGWM.Game/assets/vfx/smokes/gray_smoke.png) | Infection, venting |
| [Uppercut explosion](../sMPGWM.Game/assets/vfx/explosions/explosion_uppercut.png), [burst_standard.wav](../sMPGWM.Game/assets/audio/sound_effects/burst_standard.wav) | Detonation or activation burst |

The audit follows the [bundled definitions](../sMPGWM.Game/assets/game_data/entities/) through [ability execution](../sMPGWM.Game/Scripts/AbilitySystem/AbilityRuntime.cs), [area drawing](../sMPGWM.Game/Scripts/AbilitySystem/AreaOverlay.cs), [ship defenses](../sMPGWM.Game/Scripts/ShipSystem/ShipPresentation.cs) and [shot playback](../sMPGWM.Game/Scripts/VfxSystem/ShotPresentationController.cs). Asset suggestions are separate from implementation. Most abilities still need playback hooks once assets are chosen.
