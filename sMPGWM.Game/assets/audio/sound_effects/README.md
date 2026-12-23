# Sound effects mixing notes

**If one sound is too quiet, start with its playback gain.** Check the WAV, Godot import settings and bus routing first. Earlier adjustments used all three, so adding the same boost twice can make a clip much louder than intended.

## Where to adjust the mix

| What needs changing | Where to look |
|---|---|
| One variant sounds different from the others | Compare the source WAVs and their `.wav.import` settings. Check normalization, looping and peak headroom before editing samples. |
| One event is too loud or quiet | Adjust its gain in the `[audio]` section of [config.cfg](../../../config/config.cfg). [AudioSettings.cs](../../../Scripts/AudioSystem/AudioSettings.cs) reads these local settings. |
| A whole category needs rebalancing | Adjust the bus gain or ten-band EQ in [default_bus_layout.tres](../../../default_bus_layout.tres). Listen to every sound sharing that bus. |

[PositionalSoundPool](../../../Scripts/VfxSystem/PositionalSoundPool.cs) starts voices at −16 dB and adds the event's gain before bus processing. Distance also affects positional sounds.

Engines, Weapons, Explosions, Impacts, TargetHits and Abilities feed **Sound → Master**. Weapons, Impacts and TargetHits each compress peaks above −19 dB at 2:1. The Master limiter caps the final mix at −1 dB. It cannot repair clipping already present in a WAV.

## Pickup and mining examples

- **Item pickup** uses `item_pickup_gain_db = 9.0`. The pickup clips measured about 9 dB quieter than kits over a 100 ms window. The boost brings the voice from −16 to −7 dB before the shared Abilities bus (+3.5 dB). We left the WAVs and EQ unchanged. Only the collector hears the cue. Simultaneous stacks play about 75 ms apart.
- **Ore breaking loose** plays once at the drop position through Impacts (+1.5 dB) when an asteroid actually releases loot. Nearby players hear it. A mining pulse that yields nothing stays silent apart from the beam hum.
- **Mining hum** uses a forward loop in [the WAV import settings](shooting_mining_laser/hum_pulsating_static.wav.import). `MiningLoopSoundId` in [weapon_presentations.yml](../../game_data/entities/weapon_presentations.yml) keeps the hum playing across pulses until mining stops.

The host can spawn and collect ore in the same step. [ShipSoundPresentation](../../../Scripts/VfxSystem/ShipSoundPresentation.cs) listens for confirmed releases and pickups so both cues can play even when the drop never appears in a snapshot.

## Adding or replacing a sound

1. Import the WAV in Godot and keep its `.wav.import` file. Leave looping off for one-shots. Most clips have normalization off. The drone servos use it.
2. Register the `res://` paths under `SoundPaths` in [sound_effects.yml](../../game_data/entities/sound_effects.yml). Check which event references the group ID. Pickups and ore releases use [PreparedSoundEffect](../../../Scripts/VfxSystem/PreparedSoundEffect.cs) to pick randomly without immediate repeats. Kits and Purge use `CreateSequence()` for fixed order.
3. Compare at the same listener distance and slider levels. For short cues, compare the loudest 100 ms RMS and check sample peaks. Listen again during sustained fire, mining and rapid pickups.

## Earlier WAV edits

Commit `c804fbd5` changed the samples themselves. These gains are already in the files.

| WAV group | Change |
|---|---|
| Kits `gui_007`, `gui_009`, `gui_010` | +4.5, +3, +4.5 dB respectively |
| Shield hits `001` through `005` | +4.25, +1.25, +2.5, +3, +3.25 dB respectively |
| SMG `weapon_gatling_013` | −10 dB |

That pass also raised Abilities from −2.5 to +3.5 dB and added the TargetHits bus, combat compression and Master limiter. Check the current bus layout and config before applying any further gain.
