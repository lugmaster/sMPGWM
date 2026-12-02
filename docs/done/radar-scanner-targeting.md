# Radar scanner and ship targeting implementation plan

Status: gameplay implementation delivered; focused automated validation passes. Rendered multiplayer acceptance and performance profiling remain pending.

## Combined equipment update (2026-11-26)

The separate equipment and independent-range design below is superseded by one `radar_scanner` slot and `RadarScannerItemDefinition`. `items/radarScanner.yml` defines `basic_radar_scanner` (Range 1500) and `advanced_radar_scanner` (Range 2500), each with mass 20 and energy consumption 50. Detection and selected-target scanning share the same inclusive range, so losing range clears selection and scanner content together. The development loadout equips the basic unit, and development cargo uses the combined item IDs. The earlier implementation notes remain as historical context.

## Implementation and validation (2026-11-20)

- Playtest follow-up: per user request, fresh development loadouts now equip `basic_radar` and `basic_scanner`. Normal starter loadouts, restored equipment, enemy spawning, and power values are unchanged. The current development loadout draws 227 energy/sec against 200 production; power balancing is left to the user. Radar now explicitly reports missing equipment, power loss, disruption, or ship destruction. Focused loadout and radar-readout checks pass.
- Added radar/scanner slots at indices 15/16, continuous sensor demand, finite radius validation, and migration of the recognized 15-slot default restoration layout. Transport compatibility is now protocol 17. Starter equipment remains unchanged.
- Added shared effective weapon values, modifier validation, combat damage/cadence/reload integration, and cached sustained DPS. Reload duration is captured at reload start; fractional cadence and short overlapping reloads use consistent scheduling.
- Added local sensor state, four existing selection inputs, heading-up radar, shared relationship colors, sprite-transformed brackets, and one shared-world scanner viewport. Scanner clearing invalidates pending summaries and removes the displayed texture.
- Added authoritative scan subscriptions with session/control/subscription identity, range and power revalidation, bounded positional summaries, and ability definition IDs only. Weapon rows and local ability descriptions refresh on configuration changes.
- Final focused validation: 74 outer tests passed, including the integration wrapper running 63/63 selected Godot cases. Coverage includes sensors, scanner subscription invalidation, summary caching/malformed payloads, viewport construction, restoration, actual weapon damage, cadence/reload timing, and allocation regressions. `SMPGWM_GODOT_FIXTURES` optionally selects semicolon-separated fully qualified fixtures in the Godot runner; unset retains the complete integration suite.
- Gameplay-data validation passed: 153 definitions and 40 invalid-content rejection checks. `git diff --check` passed.
- The complete suite is not green: 17 inventory-capacity failures were reproduced in isolated HEAD (tests expect 128 slots while production starts at 192). Full runs also encountered the JSON-schema library's validation quota and variable allocation-test failures; both allocation cases passed in the final isolated acceptance run. Results are retained in `sMPGWM.Tests/TestResults/radar-acceptance.trx`; the wider failed runs are retained separately.
- Not yet verified: rendered viewport appearance/short effects, delayed RPC delivery in a live transport session, Steam multiplayer parity, and 5/10-player or 128-ship CPU/GPU/bandwidth profiling. The scanner shares ships and combat effects but excludes the existing main-camera-specific parallax CanvasLayer, leaving the viewport clear background behind the shared world.

## Outcome

Replace the radar and scanner mock images in the existing player HUD with equipment-driven ship detection, target selection, and a live close-up of the selected ship. Reuse combat relationships, equipment energy rules, ship presentation, and authoritative network state. Keep sustained weapon DPS in shared weapon-domain code so a later player weapon UI can read the same values.

Read the current repository instructions before implementation. Preserve unrelated working-tree changes, especially the user's HUD scene edits. Paths below are relative to the repository root; script paths are under `sMPGWM.Game/Scripts` unless stated otherwise.

## Agreed behavior

### Equipment and power

- Add one radar slot and one scanner slot to the common ship equipment layout. Radar and scanner definitions already exist and supply their individual radius and energy consumption.
- Radar range is longer than scanner range by game design. Use the equipped definitions rather than hardcoded ranges. Current data has radar radii 1500 and 2500, scanner radius 1000, and energy consumption 25 for each device.
- Follow established continuous equipment energy accounting and `ShipRuntime.PoweredSystemsAvailable`. Power loss or disruption disables sensors and clears contacts, selection, and scanner content.
- Agent ships ignore radar for their AI detection and targeting. Do not instantiate local HUD sensor controllers for agents or change AI behavior to depend on radar equipment. Ordinary equipment mass and energy rules still apply if an agent is equipped with a sensor.

### Detection and selection

- Radar detects other living ships within its radius and makes them selectable. A scanner is not required for selection.
- Use the existing combat relationship decision, `ShipRuntime.IsAllyOf`. Other living non-allied ships are hostile for this feature, consistent with current weapon and hostile-ability checks. Exclude the observer itself.
- Neutrality is explicitly out of scope. Do not reinterpret faction zero, add a new faction model, or change combat rules. Yellow may be reserved in the palette for the future neutrality feature but has no current classification path.
- `TargetNearestEnemySwitch` selects the nearest detected hostile ship. `TargetNearestUnhostileSwitch` selects the nearest detected allied ship. Repeated presses retain the closest unless another ship becomes closer.
- `TargetEnemySwitch` and `TargetUnhostileSwitch` cycle their respective detected contacts and wrap around. With no selection, begin with the nearest matching contact, matching the legacy behavior.
- Leaving radar range always clears selection and all scanner content. Destroying, releasing, or despawning the selected ship does the same.
- Leaving scanner range clears only scanner content. Keep selection, its main-world corner marks, and its radar distance readout while the target remains detectable.

### Radar and target marks

- Replace `radar_mock.png` with custom drawing of small square ship contacts.
- Align the radar with the player's ship rotation. Use a heading-up display with the player's forward direction at the top.
- Hostile contacts and selection marks are red; allied contacts and marks are light blue. Store alignment colors once in code and reuse them everywhere.
- Place selection corner marks around the selected ship's sprite bounds in the main view. Account for the displayed sprite's offset, scale, rotation, and camera transform.
- At the bottom of the radar, display the player's world X and Y coordinates with exactly two decimal places.
- Also show distance to the selected target, including when it is outside scanner range.

### Scanner

- Use one `SubViewport` and one `Camera2D`, sharing the existing game `World2D`.
- Show the selected ship and surrounding space, including nearby combat activity and the existing live ship effects. Do not duplicate the ship or simulate a second world.
- Keep the scanner in the lower-left HUD anchor. Display selected-target coordinates, health, shield, energy, and actual movement speed.
- Scanning requires a functioning radar, a valid selected contact, and a functioning scanner with that target in scanner range.
- Hovering the scanner opens a dropdown with weapons grouped by primary and secondary fire groups. Show every enabled weapon's sustained DPS and damage source, whether firing, idle, or reloading. A weapon assigned to both groups appears under both.
- Update weapon information when configuration or relevant effective stats change, including buff application and expiration.
- List only the target's currently selected ability loadout. **The network ability list contains only `abilityDefinitionId` strings.** Resolve names and descriptions from the local catalogue. Do not transmit ability objects, source information, cooldowns, descriptions, or other per-ability fields.

### Sustained DPS

- Calculate outgoing sustained weapon DPS from current effective values, including magazine capacity and reload timing, assuming continuous fire, successful hits, and sufficient energy.
- Include relevant buffs and debuffs. Do not adjust this statistic for current battery charge, competing weapons, current magazine progress, misses, armor, or the selected victim's defenses.
- Own the calculation in the weapon/stat domain, accessible independently of scanner UI. Combat and the calculator must use the same effective values.
- The later own-weapon UI is out of scope; the reusable domain API is in scope.

## Implementation defaults

These are implementation choices rather than additional game-design requirements. Keep visual tuning easy to adjust.

- Use inclusive range boundaries and ship-origin distance for eligibility and readouts. Use logical positions for eligibility and interpolated presentation transforms for drawing.
- On recovery of radar power or after a cleared target returns, repopulate contacts without automatically selecting one. On re-entering scanner range with selection still valid, resume scanning automatically.
- Cycle in stable entity-ID order, with entity ID as the nearest-distance tie-breaker. If the current selection does not match the requested category, start at its nearest match. If a category has no matches, retain an otherwise valid existing selection. A single candidate remains selected.
- Selection is local to the observing player. It does not change aiming, weapon firing, or the existing ability point-targeting interaction in this story.
- Render scanner imagery initially at 30 FPS and radar/selection geometry at the 60 FPS presentation cadence. Refresh contact eligibility at 30 Hz and immediately on lifecycle, power, and equipment changes. Refresh eligibility before consuming a selection input.
- Keep the scanner camera world-aligned while following the target's displayed position. Start with a modest 1.5x zoom relative to the main view and limit zoom when necessary to fit the ship with padding. Do not let rotation change framing every frame; use rotation-safe bounds for fitting.
- Keep empty panel framing stable. Hide the scanner image, stats, and dropdown when scanning is unavailable; do not leave a frozen target image. A short unavailable/out-of-range label is acceptable. Radar coordinates remain readable while the local ship exists, including without a working radar.
- Do not change normal starter loadouts automatically. Per the playtest follow-up, development loadouts equip both basic sensors and retain spare sensors in inventory; power balancing is handled separately by the user.

## Existing integration points

| Concern | Existing code and required use |
| --- | --- |
| HUD | `UiSystem/HudSystem/PlayerHud.cs`, `RadarControl.cs`, `ScannerControl.cs`; scenes under `sMPGWM.Game/scenes/ui/player_hud` |
| Composition and binding | `GamePlaySystem/GameSessionFactory.cs`, `PlayerControllerSystem/LocalPlayerBindings.cs`, `UiSystem/UiCanvas.cs` |
| Input | `PlayerControllerSystem/PlayerController.cs::SampleMovementInput`, `InputSystem/InputController.cs`; all four target flags already exist |
| Equipment | `EquipmentSystem/EquipmentSlotDefinition.cs`, `EquipmentController.cs`, `ItemSystem/RadarItemDefinition.cs`, `ScannerItemDefinition.cs` |
| Power | `StatSystem/EquipmentStatCalculator.cs`, `EquipmentDefinitionValidator.cs`, `ShipSystem/ShipRuntime.cs` |
| World contacts | `WorldSystem/GameWorld.cs::Entities`; current world limit is 128 ships, not just the 10-player session limit |
| Presentation | `ShipSystem/ShipPresentation.cs`, `ShipController.DisplayedPosition`, the `ShipVisuals/Sprite2D` node |
| Relationship | `ShipSystem/ShipRuntime.cs::IsAllyOf`, already used by `CollisionSystem/HitscanQuery.cs`, `WeaponSystem/WeaponSimulation.cs`, and `AbilitySystem/AbilityEligibility.cs` |
| Weapons and timing | `WeaponSystem/ShipWeaponController.cs`, `WeaponRuntimeState.cs`, `WeaponCadence.cs`, `ShipSystem/ShipRuntime.Weapons.cs` |
| Modifiers | `StatSystem/StatModifier.cs`, `StatValueCalculator.cs`, `AbilitySystem/AbilityPreparer.cs`, existing runtime modifier sources and behavior lifecycle |
| Ability loadout | `AbilitySystem/AbilitySelection.cs`; selected definitions, not all granted abilities |
| Network | `NetworkSystem/NetworkManager.Items.cs`, `NetworkManager.GameplayDeltas.cs`, `NetworkManager.AbilitySelection.cs`, existing topology/entity-index mapping |

## Component responsibilities

Add a small `SensorSystem` directory/namespace for coordination. Proposed names describe responsibilities; avoid creating abstractions that only forward calls.

- `ShipSensorController`: bind the controlled ship, derive sensor availability, maintain reusable contact storage, coordinate selected-target validity and scan availability. Own sensor state independently of Godot controls.
- `ShipTargetSelection`: bounded nearest/cycle algorithms over the current contacts. Keep one selected target shared by the radar, brackets, and scanner. This component may be an internal helper if a separate lifecycle is unnecessary.
- `ScannerSummaryService`: host-side construction and revision tracking of scan details, plus a local-consumer path for the host player. Transport belongs in the existing network layer.
- `ShipRelationPalette`: UI-only shared color constants or accessors. It does not decide relationships or duplicate faction rules.
- `TargetBracketControl`: draw the selected sprite's transformed corner marks in the main HUD viewport.
- Effective weapon values and sustained-DPS calculator: add under `WeaponSystem`/`StatSystem`, independently of `SensorSystem` and HUD.

`RadarControl` and `ScannerControl` consume prepared sensor state. Do not make the two controls independently discover targets, calculate DPS, query equipment on every draw, or maintain different selections. Add one file per class/enum/record and keep namespaces aligned with directories.

## Implementation sequence

### 1 Equipment slots and power

1. Append `radar` and `scanner` to `EquipmentSlotDefinition.Defaults`, preserving all existing slot positions. Apply existing category validation and enforce one slot of each sensor type.
2. Include both sensor types in equipment energy calculation and definition validation. Reuse existing mass handling and `PoweredSystemsAvailable`; do not introduce a separate sensor battery or per-render energy drain.
3. Verify the generic equipment menu creates the two cells correctly. Update sensor item descriptions that still claim the scanner enables targeting.
4. Audit slot-array lengths throughout replication, restoration, snapshots, fixtures, and tests. Existing restoration validates exact layout lengths: migrate the recognized old default layout by appending two empty slots, and reject unknown incompatible layouts through existing validation. Do not silently truncate equipment. Follow existing protocol compatibility handling for changed wire layouts.
5. Validate finite sensor ranges and avoid double-overflow or unsafe float casts during radius comparisons. Do not require a scanner's radius to be shorter in the generic data model; both radar and scanner eligibility must hold regardless of modded values.

### 2 Shared effective weapon values and sustained DPS

Current code reads `WeaponItemDefinition.Damage` and `AttackSpeed` directly. `WeaponRuntimeState` fixes magazine capacity and reload duration at construction. `ShipStat` has no weapon damage/cadence/reload entries, and `AbilityPreparer` currently admits only shield-maximum and energy-production modifiers. A scanner-only buff multiplier would therefore be incorrect.

1. Introduce an effective weapon-value result and resolver using the existing modifier infrastructure and `StatValueCalculator` convention: `(baseline + flat) * (1 + increasedFraction)`, with established finite-value validation.
2. Extend the existing modifier path for weapon damage, attack speed, and reload duration so these changes affect both actual shots/reloads and inspection. Keep magazine capacity from the equipped definition unless an existing supported configuration mechanism changes it. Do not create a second buff registry or new gameplay ability content just to demonstrate the feature.
3. Make shot admission, damage application, and reload scheduling consume the resolved values. Preserve item-owned cadence, ammo, shot identities, and existing revision guarantees. Support zero effective attack speed as disabled; cap positive cadence at the existing simulation-supported maximum. Do not reset cooldowns merely to refresh a statistic.
4. Define modifier timing explicitly: damage and cadence changes apply to subsequent accepted shots; a reload records its effective duration when it begins, and later modifier changes affect subsequent reloads. Extend restoration/sync invariants as necessary rather than violating the existing fixed-duration checks.
5. Cache resolved values and sustained DPS by the relevant equipment/modifier revisions. Recompute on relevant change, including modifier expiry, rather than on every render or every unrelated resource update.
6. Expose the effective values and sustained DPS through a domain API usable for any equipped weapon, including the local player's weapons. The scanner consumes this result; it contains no alternative formula.

Combat executes at 60 simulation steps per second. Reload starts on the last magazine shot and overlaps that shot's cooldown. For an integer shot interval `P` ticks, magazine capacity `N`, effective damage `D`, and effective reload duration `R` ticks:

```text
cycleTicks = (N - 1) * P + max(P, R)
sustainedDps = N * D * 60 / cycleTicks
```

This is a reference case, not a universal replacement for cadence logic. Fractional attack rates preserve fractional tick phase; use a shared scheduling primitive or equivalent verified domain calculation for those cases. Do not round every interval upward or use `N / rate + reloadSeconds`, which double-counts overlapping time. Do not perform unbounded tick-by-tick simulation during stat refresh. Energy weapons without magazines use effective damage times effective cadence under the agreed sufficient-energy assumption.

The existing `WeaponRuntimeStateTests.SixtyRoundsReloadAt236AndFireAgainAt326` provides a useful regression case: a 60-round magazine at 15 shots/sec with a 1.5-second reload repeats at tick 326.

### 3 Sensor contacts and selection

1. Bind through `LocalPlayerBindings` and compose through the current session factory. Reuse one concrete world ship collection and a reusable contact array sized for `WorldTopology.MaxEntities`; start with linear distance checks rather than adding physics areas or a spatial index.
2. Cache equipment-derived radii and availability when equipment/runtime state changes. Poll range at the agreed cadence; subscribe to release/death/unbind paths for prompt invalidation. Always revalidate a retained target before use.
3. Keep stable target identity and lifecycle validation so pooled/recycled ships cannot silently inherit selection. Clear on controlled-ship change, death, unbind, session teardown, or topology reset.
4. Route the existing four input flags from the established single input sample and Flight-context gate. Preserve modifier-key precedence already in `InputController` and blocking-window/focus behavior. No additional input polling in HUD controls.
5. Use bounded iteration for cycling. Cover zero/one/many candidates, removal of the selected contact, relation changes, and switching between hostile and allied categories.
6. Maintain scanner availability separately from selection. Scanner unequip/range loss clears scanner content and its pending summary, without clearing a still-valid radar selection. Radar unequip/power loss clears everything.

### 4 Radar drawing and selection brackets

1. Remove the radar mock texture reference and replace `RadarImage` with a custom drawing area plus labels. Keep the existing lower-right anchor and reserve label space outside the circular plotting area.
2. Compute contact offsets relative to player position, rotate by the negative displayed ship angle with the forward-axis correction, and scale by equipped radar radius. Ships currently fire along local +X; account for this when putting forward at the top of the radar.
3. Draw fixed-size squares, clip to the radar plotting region, and distinguish the selected contact without introducing a second relationship palette.
4. Format player X/Y to two decimal places. Update coordinate/distance strings at a modest display cadence, and only assign changed text. Clear target distance when selection clears.
5. Get the selected sprite's actual local rectangle, transform its corners through displayed world and main viewport transforms, and draw short corner segments. Keep marks aligned during interpolation, rotation, scaling, camera zoom, and correction snaps. Do not derive them from collision bounds.
6. Put bracket rendering in the local HUD so it does not alter remote ships' scene visibility or get captured by the scanner. Offscreen marks are clipped; directional offscreen indicators are out of scope.

### 5 Authoritative scanner summaries

Basic position, movement, health, shield, energy, and faction data already replicate for world ships. Additional scanner detail cannot assume all remote equipment/abilities exist locally: live remote equipment publication iterates player participants, and selected ability information is not generally broadcast to observers.

1. Add one active scan subscription per player, using the existing network/session boundaries. The host validates sender ownership, current controlled ship, radar/scanner equipment and power, target identity/aliveness, and both ranges. Revalidate while subscribed, not only at initial request.
2. Build the same summary for the host player's local scanner without requiring an RPC round trip. Cover player and agent targets identically.
3. Use only scalars and arrays in a predefined positional schema. All ship references on the wire use existing numeric entity indices. Include session/control-generation/subscription identity and a summary revision so late replies cannot populate a different target or a new scan session.
4. Weapon rows contain stable equipped-slot identity, primary/secondary group membership, weapon definition ID, current sustained DPS, and damage-source ID. Resolve presentation names locally. Do not transmit the target's inventory.
5. The abilities payload is exactly a string array of selected `abilityDefinitionId` values. Preserve selection order and deduplicate repeated definition IDs for this display. No per-ability metadata or source identifiers. Resolve text from the shared local gameplay catalogue.
6. Refresh summaries when equipment/groups, effective weapon stats, or selected ability definitions change. Check revisions cheaply at the normal network cadence and transmit changed summaries only. Mere firing or reload progress does not change the sustained-DPS rows.
7. On range/power/equipment loss, destruction, or teardown, cancel the subscription and clear UI immediately. Invalidate pending replies. Returning within scanner range creates a fresh subscription identity even for the same selected ship.
8. Bound payload sizes using existing weapon-slot and ability-selection limits, validate enum masks/indices/finite DPS/definition IDs, and use existing authority-message and request-rate policies. Exercise stale and malformed payload handling in tests.

Ranges gate gameplay presentation and this summary service, not global network secrecy. Existing base ship state replicates broadly; network interest management is out of scope.

### 6 Scanner viewport and HUD

1. Replace the scanner mock texture with a `TextureRect` displaying the scanner viewport texture. Give the `SubViewport` a nonzero render size matching the image region, share the gameplay `World2D`, and parent its `Camera2D` under that viewport. Do not reparent the actual target.
2. Keep the main camera unchanged. Update scanner camera position from target presentation after interpolation/corrections, without independent positional smoothing lag. Apply the default world-aligned zoom and fit padding.
3. Exclude HUD, scanner output, and target-bracket overlays from the scanner render. Audit `CanvasLayer`, 2D visibility layers/cull masks, background placement, and effects that depend on the main camera. Reuse existing world visuals and avoid recursive capture.
4. Disable scanner viewport input and audio listeners. The outer control handles hover/dropdown interactions through existing UI pointer filtering so inspecting the panel does not accidentally fire weapons into the game world.
5. Schedule `UpdateMode.Once` at the chosen image cadence while a scan is valid and visible; otherwise disable updates. Force a fresh frame after a target switch before showing the image. Hiding/clearing the displayed texture is required because disabling viewport updates alone preserves its last frame.
6. Show target X/Y, health/shield/energy current and capacity, and speed from actual replicated velocity magnitude. Use existing formatters/widgets where suitable. Do not display maximum movement speed as current speed.
7. Build the hover dropdown from the current summary: primary weapon rows, secondary weapon rows, then selected abilities resolved by ID. Keep it updated while open, within screen bounds, and dismiss it when the scan clears or the control unbinds.
8. Preserve the user's lower-left anchor. Adjust the inner control layout to fit image and readouts; the current centered image offsets are not the final panel size. Test common HUD resolutions and prevent overlap with the hotbar and radar.

Godot supports rendering a SubViewport through its texture and making a camera current within its nearest viewport. `UpdateMode.Once` returns to disabled after one frame. Verify behavior against the installed project engine version using the [SubViewport reference](https://docs.godotengine.org/en/stable/classes/class_subviewport.html), [Camera2D reference](https://docs.godotengine.org/en/stable/classes/class_camera2d.html), and [viewport guide](https://docs.godotengine.org/en/stable/tutorials/rendering/viewports.html).

## Validation and acceptance

### Automated checks

- Equipment slots accept only the intended categories; existing slot indices remain unchanged. Verify sensor demand/mass, power/disruption transitions, and known old-layout restoration.
- Radar detects self-excluded living ships at and around range boundaries; scanner has an independent radius. Validate sensor swaps, missing scanner, scanner-only loadouts, and range shrink.
- Test all four selection inputs, nearest ties, stable cycling, category changes, no matches, single matches, destruction, despawn, pooled entity reuse, and focus/input gating.
- Compare sustained DPS with actual accepted-shot timing for integer and fractional rates, one-round magazines, tick-rounded reload durations, and reload shorter/equal/longer than cooldown. Verify modifiers affect actual damage/cadence/reloads and DPS consistently on application, refresh, and expiry.
- Verify summaries for player and agent targets, a weapon in both groups, configuration changes, selected ability changes, and buff changes. Assert the ability payload contains only definition-ID strings and resolves locally.
- Exercise host/client parity, late join, changed control generation, delayed replies after target switch/range loss/re-entry, malformed payloads, and cleanup after disconnect/world reset.
- Extend relevant equipment, weapon, runtime-modifier, replication, and restoration suites. Run the solution build and test project using established repository tooling; use the command-monitor skill when running long commands.
- Any test-support code added to `sMPGWM.Game` needs the prescribed unique `TEST-SUPPORT` markers and consuming-test references. Prefer pure domain tests without production hooks.

### Visual and multiplayer checks

- Rotate and move the player: forward stays at radar top, square positions are correct, coordinates have two decimals, and selected-target distance continues updating outside scanner range.
- Check brackets against translated/scaled/rotated sprites and interpolation corrections. Verify they do not appear in another player's UI or inside scanner imagery.
- Observe selected ships firing, moving, receiving effects, and being destroyed. Check remote and agent targets outside the main camera view to catch main-camera-dependent VFX culling.
- Leave scanner range: image, stats, and dropdown disappear, while radar selection/distance remain. Leave radar range: selection and all target content disappear. Return to scanner range while still selected: a fresh live view and summary appear.
- Change weapon groups/equipment and apply/expire a weapon modifier while scanning. DPS matches combat values and the selected ability list updates without transferring ability metadata.
- Test 5-player and 10-player sessions, plus a world near the existing 128-entity limit with combat effects. Profile CPU, GPU, allocations, bandwidth, and stable 30 Hz network cadence with scanner on/off. One extra viewport is per local observing client, not per ship.
- Warm contact/selection/drawing loops should avoid recurring managed allocations. Keep string formatting at the display cadence and summary allocations tied to changes. Do not add a spatial index or new render architecture unless measured results justify it.
- Check whether a 30 FPS scanner misses visibly important short effects; adjust its render cadence to 60 FPS if required and supported by profiling. This changes presentation cost, not simulation/network cadence.

## Completion criteria

The feature is complete when equipped, powered sensors drive the agreed range behavior on host and clients; existing combat relationships govern selection and colors; the scanner shows the live shared world and current target data; grouped weapon DPS comes from the reusable effective-weapon calculation; ability synchronization contains only definition IDs; and lifecycle/performance checks pass.

Keep neutrality, AI radar-driven behavior, automatic aiming, ability-target integration, private-information replication redesign, new buff gameplay content, and the future own-weapon UI out of this story.
