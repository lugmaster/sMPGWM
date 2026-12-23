# Running tests

Run from the repository root with .NET 8 and Godot 4.7.2 .NET. Import the game in Godot once so its imported assets are available. Set `GODOT_BIN` to the Godot console executable if needed.

```powershell
dotnet test sMPGWM.Tests
```

The default run includes managed tests, headless Godot groups and rendered checks. Each Godot process uses a disposable project and user directory. The run settings keep native fixtures inside Godot. Use `--no-build` for repeat runs or `--filter 'FullyQualifiedName~Inventory'` for managed cases.

To save PNGs of the menus and HUD with the rendered checks, set `SMPGWM_STATION_UI_CAPTURE` to an absolute output directory.

```powershell
$env:SMPGWM_STATION_UI_CAPTURE = Join-Path $PWD 'artifacts/ui-theme'
dotnet test sMPGWM.Tests --filter 'FullyQualifiedName~GodotIntegrationTests.Rendering'
```

For drone previews, set `SMPGWM_DRONE_CAPTURE` to an absolute PNG path for the six colors. Set `SMPGWM_DRONE_FRAMES` to a directory for a 30 FPS repair flight between two ships.

Set `SMPGWM_KIT_CAPTURE` to an absolute PNG path for a side-by-side preview of the five kit colors. The rendered check compares two frames to verify that each stream rises.

Set `SMPGWM_TRACER_CAPTURE` to an absolute PNG path to compare the original laser, plasma, SMG and heavy cannon sprites on the left with their glowing versions on the right. The check verifies core alignment, glow color, warmup resource reuse and visibility at minimum camera zoom.

Set `SMPGWM_MINING_CAPTURE` to an absolute PNG path to see the mining laser at two peaks, the dim interval and the pause before the next stroke. The check also verifies that a blue ripple expands beyond the beam at the contact point.

Set `SMPGWM_ORB_CAPTURE` to an absolute PNG path to capture the Disruptive Explosion casting cloud, travelling orb and detonation together. The `orb` check also verifies the held orb, positional audio and cleanup.

Set `SMPGWM_TARGET_CAPTURE` to an absolute PNG path such as `Join-Path $PWD 'artifacts/target.png'` to save the Disruptive Explosion aiming preview. The `target` check compares the grey range border, green area and white outlines on eligible ships against the same scene before aiming and after cancellation.

Set `SMPGWM_MINING_HOVER_CAPTURE` to an absolute PNG path to save the mining preview from the same check. It verifies that the white outline follows the pointer between two rotated asteroids and disappears when the pointer leaves or aiming ends.

## Starter combat balance

Run `dotnet test sMPGWM.Tests --filter FullyQualifiedName~StarterCombatBalanceTests --logger "console;verbosity=normal"` to see shot and recharge counts, remaining hull and surviving enemies. The simulation uses the bundled starter loadout, weapon admission, reloads, energy use, shield regeneration and damage resolution at 60 physics steps per second.

The player focuses one fighter at a time and activates Shield Recharge at or below half shield when power and cooldown permit. The scenarios vary recharge timing and shot accuracy. Fighters start firing after a quarter second and all their shots hit. At fixed range, perfect fire and prompt recharges let the starter survive five Tier 1 fighters. Six overwhelm it. Movement, target selection and human aiming still need playtesting.

## Optional integrations

Run the local ENet station and combat presentation scenarios or the designer export check separately. The latter requires Python and `tools/gameplay-validation-requirements.txt`. These commands clear the default category filter so NUnit can select explicit cases.

```powershell
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~StationTransportTests'
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~DesignerAbilityExportTests'
```

The presentation transport scenario checks a live shot, a drone launch, a kit use and a Purge cast. It drops a second shot and Purge during movement recovery and verifies the client sees each shield contact, consumable use and accepted Purge cue once. The remote player selects and activates Shield Block from the development loadout. The test checks that the shield remains visible while the battery drains and that releasing the button removes the effect on both peers.

The orb transport scenario equips the remote player with Disruptive Explosion. It checks that the client can place and detonate an orb and that both peers agree on disruption and the cooldown deadline.

The mining transport scenario checks that a remote player can start mining a specific asteroid, see successive cuts and mining progress, then stop the beam and looping sound by moving. It also checks that a drop collected in the same step triggers one ore release and one pickup for the client and keeps the pickup silent for the host.

The LAN restoration scenario debits the remote wallet, incurs a station fine, exits the client process and restarts the host from an in-memory capture. A new client process with a separate user directory receives a fresh wallet and landing clearance. Another process reuses the original user directory and recovers the account, balance and fine. The test verifies payment on both peers. The client directories are isolated from the player's actual Godot data.

The world resource codec tests report serialized bytes and managed allocations for 32 moving drops with five and ten simulated players. Each iteration encodes once and decodes once per remote player. These measurements exclude the transport and rendering.

Run the host repair check to activate a repair drone at the universe spawn with the game camera and 2D listener. It verifies healing, green beam pixels, the Abilities bus peak, and cleanup. It uses Forward+ with D3D12 on Windows and the dummy audio driver. Set `SMPGWM_DRONE_HOST_CAPTURE` to an absolute PNG path to save the world viewport.

```powershell
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~GodotIntegrationTests.DroneHost' --logger "console;verbosity=normal"
```

Run the combat profile on its own for timing measurements. The test uses Forward+ with D3D12 on Windows and the dummy audio driver by default. Ten ship controllers activate weapon kit effects together and fire a combined 30 shots every four simulation steps alongside four active pirate stations. Each 300-frame pass measures one rendering process with simulated players. Run the ENet checks separately for transport.

```powershell
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~GodotIntegrationTests.CombatProfile' --logger "console;verbosity=normal"
```

The default fixture performs its first movement and gameplay encode during combat. Set `SMPGWM_COMBAT_READY_HOST=1` to run an idle update and publish the initial fixture state before the volley. Set `SMPGWM_COMBAT_SKIP_PREPARE=1` to omit CPU preparation in either fixture. These switches only affect the profile. For a comparison, run each combination in five or more fresh processes in both Debug and Release. See the [measurements](../docs/combat-measurements.md) for what each timer includes.

The report separates first-volley submission, main-thread JIT compilation, host encoding, render setup, viewport CPU and GPU timings, draw calls, canvas pipeline compilations and the intervals around drawing. JIT time is included in submission and encoding. The first interval starts at submission. Later intervals run from one post-draw callback to the next. Viewport timings arrive asynchronously and omit the final buffered frames. The pre-draw to post-draw interval includes driver and presentation waits. Compare it with a separate run using `SMPGWM_COMBAT_NO_VSYNC=1` to estimate the effect of display pacing. This switch only affects the disposable profile process.

For a separate **audible** check on Windows, set `SMPGWM_COMBAT_WASAPI=1` for one run with VSync enabled. The test requires WASAPI, an advancing audio mix clock and activity on Master, Weapons and Impacts. It reports the selected output and reported latency. Listen on the actual device to judge the balance of remote cues. The inferred remote start counts subtract local starts, combined cues, culls and drops from the scripted requests. A started voice can still be interrupted.

To compare remote combat audio, run the profile once with `SMPGWM_COMBAT_AUDIO=current` and once with `SMPGWM_COMBAT_AUDIO=grouped`. Keep the audio driver, VSync and output volume fixed. Both runs group matching remote sounds at least 400 pixels from the listener. Only `grouped` also combines nearer voices with the same playback tick, position, sound, bus and gain. This switch applies only to the profile.

Each run counts remote origins still playing at the first process callback after each volley draw. The nine counts follow shooter order for both launch and impact positions. Each shooter can contribute once per volley, giving 675 opportunities per pool. Compare these counts alongside local starts and preemptions. Use WASAPI to listen for distinct bearings and local fire under load. A surviving voice alone cannot establish perceived direction or balance. Unset `SMPGWM_COMBAT_AUDIO` for frame timing runs.

With either comparison mode enabled, set `SMPGWM_COMBAT_WAV` to an absolute `.wav` path to save the Master bus stereo mix. Use different paths for the two runs, such as `Join-Path $PWD 'artifacts/combat-current.wav'` and `Join-Path $PWD 'artifacts/combat-grouped.wav'`.

## Python tools

Use Python 3.11 or newer with Pillow, NumPy and the packages in `tools/game_data_designer/requirements.txt`. Discover each tool separately because some test modules share names.

```powershell
foreach ($folder in 'linux', 'art_board', 'asset_browser', 'asteroid_generator/tests', 'celestial_exporter', 'game_data_designer/tests') {
    python -m unittest discover -s "tools/$folder"
    if ($LASTEXITCODE) { throw "Tests failed in $folder" }
}
```
