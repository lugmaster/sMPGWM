# Factions update follow-up

These changes start at `52037b0a` and address the [earlier review](factions-update-c63694d0-review.md). The Tier 1 entities, schemas, 60 Hz simulation and 30 Hz network cadence are unchanged. Hosts and clients must both use **protocol 46**.

## What changed

| Area | Decision and verification |
|---|---|
| Audio configuration | Removed the two buses without senders and the trim for a track outside all three playlists. The six effect buses keep their gain, EQ and compression settings. Music and Sound feed Master. Godot tests check the routes, gain levels, playlist trims and playback transitions. |
| Host snapshots | A save drops mining because it has no asteroid lock. Equipment reconciliation, tool activation and capture share the same demand calculation. Capture retains repair draw and adjusts the saved depletion condition and movement permission together. Live state and network replication keep their existing behavior. |
| Mining input | Hover and click check the same stationary, neutral-target and tool-mount range rules. Clicking at the same point reuses the pick and checks the current asteroid identity and generation. A different point gets a fresh pick. The host still validates equipment, selection, movement, target and obstruction independently. |
| Presentation events | Networking validates the sender, join state, session and payload. The presentation controller admits each tool pulse once against its local or remote clock. The slower clock protects replay history from early eviction. Both shot windows use one 64-sequence bitmap implementation and keep their own retention and capacity policies. |
| Weapon readings | The ship runtime resolves solo and grouped weapon values together when the equipment snapshot or weapon modifier revision changes. Simulation, UI rates and tooltips consume those values. Input revision, trigger mask, operating state, reload and cooldown checks stay live. |
| Glow textures | The [64 MiB limit](../sMPGWM.Game/README.md) applies to unique padded RGBA8 sheets. It allows five 12.5 MiB sheets and reserves room in the graphics budget for other effects. The bundled sheets total 75,040 bytes. Tests use a placeholder atlas to reject the 800 MiB example on the sixth distinct sheet before reading pixels. |
| YAML loading | Upgraded YamlDotNet to 18.1.2 for [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h). NuGet reported no vulnerable packages in the game dependency graph, including transitive dependencies. Tests cover invalid collection keys in both data and schema, bundled catalogue loading and designer exports. |

## Measurements

### UI and weapon values

In an instrumented headless Debug run with two paired lasers firing, 1,000 unchanged HUD and inventory Stats refreshes called `FiringDemand` 2,000 times. Full resolutions fell from 8,000 to zero after the cache was populated. Total time fell from 7.73 to 2.42 ms. Both runs allocated zero managed bytes on the measured thread. Temporary counters were removed. The allocation and invalidation tests remain in [PairedWeaponTests](../sMPGWM.Tests/PairedWeaponTests.cs).

### Mining and station resources

[OreReleaseBatchTests](../sMPGWM.Tests/NetworkSystem/OreReleaseBatchTests.cs) runs the Mk1 pulse and yield calculations, encodes the positions and verifies every decoded release. The table counts modeled reliable RPC calls to ready peers over each 40–50 second simulation. Actual packet counts depend on transport framing. A pickup, full batch or join can cause an earlier flush.

| Miners and timing | Individual calls | Batched calls | Peak calls before and after |
|---|---:|---:|---:|
| 5 synchronized, equal rocks | 200 | 40 | 20 → 4 |
| 10 synchronized, equal rocks | 900 | 90 | 90 → 9 |
| 10 synchronized, mixed rocks | 873 | 423 | 63 → 9 |
| 10 staggered, mixed rocks | 873 | 774 | 18 → 9 |

The host still owns mining, loot, pickup and station resources. Only the cosmetic release notification changed format. The local ENet scenario verifies that a client receives the release event before its same-step pickup.

Bundled stations already cover normal shield demand. For a modded deficit at 100 energy/s and 250 shield/s, an hour of catch-up took 23–32 ms before the change and under 0.01 ms afterward. The runtime skips whole periods only when the exact shield value recurs with zero energy outside downtime and recovery. Five fixtures agree exactly with 216,000–216,002 individual steps. A nearly repeating deficit at 99.99999999999 energy/s still took 24.77 ms in the default run. Skipping that drift would change the final shield value.

### First volley and rendering

Two [isolated combat profiles](../sMPGWM.Tests/README.md#optional-integrations) used a GeForce RTX 4060 Ti, D3D12 Forward+, dummy audio, 10 simulated ships, four stations and 300 frames each. The second pass disabled VSync only in the test process. It submitted the same scripted ticks faster than real time.

| Measurement in ms | VSync enabled | VSync disabled |
|---|---:|---:|
| First submission start through post-draw | 16.91 | 17.63 |
| First volley CPU, including JIT | 9.51 | 9.41 |
| First host encode, including JIT | 4.26 | 4.41 |
| Main-thread JIT during volley and encode | 11.89 | 11.89 |
| Subsequent frame interval median / p95 | 16.67 / 17.99 | 0.70 / 2.87 |
| Subsequent pre-draw to post-draw median | 15.74 | 0.40 |
| Viewport CPU / GPU p95 | 0.39 / 0.24 | 0.22 / 0.08 |
| Host encoding p95 | 0.122 | 0.092 |

The first submission compiled 306 methods on the submitting thread in both passes. Compilation consumed most of the first volley and encoding time. A separate cold run took 25.74 ms through post-draw. First-frame time and the VSync-on p95 can still exceed 16.67 ms. The VSync comparison indicates substantial presentation waiting. The callback interval includes driver work and cannot isolate a swap-chain wait. Viewport timings arrived after two draws, with 299 samples per pass. These measurements cover a single rendering process and exclude end-to-end network latency.

Canvas draw calls were 108 on the first frame, then 188 median and 288 p95. No canvas pipeline compiled during either measured pass. The loading viewport already draws samples with shared glow materials and prepared particle resources. Keep shader and particle preparation as implemented. A future first-frame experiment should measure moving CPU initialization into loading, including the cost to startup and any change to live state.

### Audio saturation

Both pools reached 24 voices. Each started all 225 local requests. Out of 2,025 remote requests per pool, weapons started an inferred 373, combined 10 and dropped 1,642. Impacts started an inferred 517, combined 294 and dropped 1,214. A further 178 weapon and 297 impact voices were interrupted early. No requests were distance-culled. Starts do not guarantee complete playback.

The script sends 30 requests per pool every four ticks. That puts 120 requests inside the 15-tick priority window. Local cues take precedence and 12 local starts fit in that interval. Combining applies only to identical remote cues at least 400 pixels away. Four of the nine remote ships sit within 400 pixels of the listener, so their 12 shots per volley compete for the remaining voices. Even at longer range, combining requires an active matching voice for the same tick. Keep the existing pool size and priority policy pending a listening comparison of nearby remote cue grouping.

A separate Windows WASAPI pass used the default output at 48 kHz with 10 ms reported latency. Its mix clock advanced 4.96 s and Master, Weapons and Impacts peaked at −4.2, −16.3 and −14.1 dB. This checks driver and mix activity. Perceived balance and playback at the physical speakers require listening.

## Validation on Windows

| Suite | Result |
|---|---|
| Default .NET and Godot | 1,176 entries passed, including four headless fixture groups and 11 rendered checks |
| Explicit integration and performance | 11 local ENet scenarios, designer export, host drone rendering and the combat profile passed |
| Designer JavaScript and Chromium | 63 tests passed and the isolated browser smoke test passed |
| Python tools | 216 passed, one existing Windows symlink test skipped |
| Gameplay data | 622 definitions in 61 documents passed reference and cycle checks |
| Source checks | No changes under `sMPGWM.Game/assets`. No new gameplay LINQ, test hooks or signals. Git whitespace checks passed. |

On the first ENet run, `RemoteThrustersShieldImpactAndHud` timed out after receiving the shield ripple and other cues without the live shot. The unchanged test passed in isolation and again in a complete rerun. The available log does not establish whether the unreliable event was lost, expired or cleared during recovery. No assertion, timeout or delivery policy was relaxed.
