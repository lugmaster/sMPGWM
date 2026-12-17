# Ability rework verification

Run these checks from the repository root. Game data changes require matching definitions on every peer. The designer uses a fresh `designer-data-v5` volume. Its [authoring guide](../../../tools/game_data_designer/README.md#author-abilities) covers the source format, categories and runtime slots.

## Playing the development loadout

Equip the amplifier in a high-tech slot. Open **Runtimes**, drag a runtime from cargo into each slot, then drag an installed skill to a hotbar cell. Dropping an amplifier that grants several abilities opens the skill picker. A cooldown locks its runtime until the displayed deadline. A shortcut retains its skill when you change the installation.

Equip a drone or kit type in a tool fixture and drag a stack onto the hotbar. All stacks of that item share a cooldown. Drones open the ship picker and accept eligible targets of any faction, including your own ship. Kits activate on your ship immediately. Fire the hazardous launchers using the existing primary and secondary weapon controls. For Psionic Drain, place the circular preview within 600 units of the ship. Right-click or press Escape to cancel.

## Catalogue and automated tests

| Check | Result |
| --- | --- |
| `python tools/validate_gameplay_data.py` | 471 definitions across 56 documents, 79 invalid cases rejected |
| Rebuilt designer container, Python unittest discovery | 89 passed |
| Designer frontend | 39 Node tests passed. Chromium smoke and form checks covered 474 records and 8,855 scalar fields. |
| [Designer export into the game](../../../sMPGWM.Tests/DesignerAbilityExportTests.cs) | Created, renamed, exported and loaded custom runtime and drone sources with a shared ability. |
| `python tools/run_tests.py --no-build` | 1,854 passed across five test groups, including the Godot integration runner. All 1,287 in-engine cases passed. A focused run passed all 15 cases, including two new tests for identical generators and separate drone stacks. |
| `git diff --check` | Passed |

The single-process `dotnet test sMPGWM.sln --no-restore --verbosity minimal` run hit the Newtonsoft.Json.Schema validation quota. The repository runner separates the schema-heavy groups into different test processes. Run an ordinary solution build first when using `--no-build`. Godot cases run inside the integration test. Explicit process tests require separate invocation.

## Consumable targeting follow-up

After the full run, 109 focused .NET cases, 51 Godot cases, 39 designer catalogue tests and the explicit designer export test passed with the updated category rules. [Consumable targeting tests](../../../sMPGWM.Tests/ConsumableTargetingTests.cs) exercise friendly and hostile targets, self-casts, range, wrecks and rejected requests. [Local binding tests](../../../sMPGWM.Tests/LocalBindingIntegrationTests.cs) verify that kits activate immediately and drones open the ship picker.

## Ten ships at 60 physics steps and 30 network ticks per second

[TenShipCombatMeasuresOverlappingCloudsStackedInfectionAndLateJoin](../../../sMPGWM.Tests/WeaponSimulationTests.cs) warms up for 240 physics steps. The next 360 steps include overlapping drain clouds, stacked Infection, six impacts and 180 network ticks. The measured work produced 128 gameplay deltas in 15.70 ms and allocated 55,296 managed bytes on the test thread. Encoding and decoding late-join gameplay, projectile and cloud state at tick 366 took 1.80 ms and 76,896 managed bytes separately. These timings exclude rendering and transport.

## Ten processes over ENet

```powershell
python tools/run_shield_slice.py --players 10 --impaired --variants --evidence-prefix ability-rework-
```

The [transport scenario](ability-rework-cleanup-equipment-resources-variants-enet-10-impaired.txt) uses two authored shield abilities, ownership changes, late joins, 1% packet loss and 20 to 60 ms delay each way. All 80 casts succeeded. The ten peers agreed across 7,362 observations and 1,132 entity revisions. The host averaged 0.4061 ms per simulation step over 5,750 steps, with a maximum of 33.5830 ms and mean publication spacing of 33.4862 ms.

A scripted reactor removal can coincide with a late client's generator swap. The fixture retries a rejected stale transfer with the current inventory revision. Two earlier runs completed all casts and logged an ENet channel 0 send error as several clients disconnected together. The final scenario retains the full 72-second minimum client observation window and staggers departures by client index. Concurrent disconnects remain a transport caveat.

The process test exercises ENet on the local machine. Steam transport and rendering performance remain unmeasured.
