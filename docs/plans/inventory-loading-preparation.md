# Inventory preparation during loading: implementation handover

Status: plan and test specification only, 2026-12-02. Runtime changes and new executable tests are not part of this handover.

## Requested outcome

Prepare the inventory presentation and its initial bindings while the loading screen is active. The first player-requested opening after loading must not instantiate the menu, construct its slot controls, or perform deferred initialization that stalls gameplay. Retain the existing fast reopening behavior and correct cleanup on ship/session changes.

The user selected **4,000 occupied slots** for the stress test, leaving space for moves and stack merges. Do not substitute a smaller workload or interpret this as 4,000 units of a stackable resource.

Current inventory limits:

- `InventoryController.InitialCapacity`: 192 slots.
- `InventoryController.GrowthChunk`: 64 slots.
- `ItemContainer.MaxCapacity`: 4,096 slots; the network snapshot limit uses the same constant.
- Filling 4,000 slots through normal growth produces **4,032 allocated slots, 4,000 occupied, 32 empty**.

The performance budgets below are proposed acceptance targets, not measurements of the planned implementation. Do not silently relax them to make a run pass.

## Current behavior and evidence

The recent fix retains the inventory window when it closes. It hides the window, unbinds model events and interaction callbacks, closes popups, and refreshes cargo on reopening. Explicitly unbinding a closed inventory discards the retained window. Disabling navigation also discards it.

Measured headless reopening improved from approximately 76–85 ms to 2–4 ms with the development inventory. First opening still performs initialization; earlier measurements ranged around 65–150 ms. These are CPU-side measurements with the development inventory, not evidence that rendered opening is hitch-free or that 4,000 occupied slots meet the budget. The user's visible first-open lag remains the problem to solve.

Relevant code:

| File | Role and change to consider |
| --- | --- |
| `sMPGWM.Game/Scripts/GamePlaySystem/GameSessionFactory.cs` | The async `network.SessionReady` handler verifies bindings and awaits celestial readiness before completing initialization. Integrate presentation preparation into this loading gate. |
| `sMPGWM.Game/Scripts/GamePlaySystem/SessionInitialization.cs` and `SessionInitializationStage.cs` | Add explicit inventory-preparation progress/readiness and cancellation handling. `Synchronize` currently assumes its final callback is synchronous. |
| `sMPGWM.Game/Scripts/GameFlowSystem/GameFlowManager.cs` | Loading ends when initialization reaches Ready and the coordinator becomes Active. Preserve this ownership. |
| `sMPGWM.Game/Scripts/PlayerControllerSystem/LocalPlayerBindings.cs` | `VerifyReady` currently proves model/baseline/transfer/hotbar readiness, not presentation readiness. `Refresh` unbinds before rebinding. |
| `sMPGWM.Game/Scripts/UiSystem/UiCanvas.cs` | `BindInventory` only binds a menu that already exists. Separate preparation of a retained view from opening an interactive inventory. |
| `sMPGWM.Game/Scripts/UiSystem/OverlayMenuSystem/UiWindowManager.cs` | `Open` still lazily creates the first inventory window. Preserve retention, focus order, popup cleanup, and cache invalidation. |
| `sMPGWM.Game/Scripts/UiSystem/OverlayMenuSystem/InventoryMenu/InventoryMenu.cs` | `BindViews` subscribes to models and renders inventory/equipment. Separate presentation preparation from interaction registration where necessary. |
| `InventoryContainer.cs`, `EquipmentContainer.cs`, `FixtureEquipmentPanel.cs` in the same directory | Prepare toolbar, equipment, and fixture controls as well as cargo. |
| `InventoryProjection.cs`, `InventoryViewState.cs` in the same directory | Projection/reconciliation currently allocate and scan/sort inventory data. Profile them at 4,000 occupied slots. |
| `sMPGWM.Game/Scripts/UtilitySystem/UiComponents/ItemGrid.cs` | `Render` currently builds a native control for every projected slot and reapplies every binding. Reusing the scene alone does not remove this work. |

## Preparation and readiness contract

Introduce an explicit preparation operation, for example `PrepareInventoryPresentationAsync`. This is a proposed API, not an existing method. It must prepare the same retained view that a later ordinary `OpenMenu(InventoryMenu)` reveals.

1. Start after the local participant, controlled ship, inventory/equipment baseline, and transfer/hotbar models are bound. Cover host, joining client, and restored-session startup.
2. Keep the loading screen visible and gameplay input unavailable until preparation finishes. Add meaningful progress text such as "Preparing inventory...".
3. Instantiate/add the inventory scene, run its normal ready lifecycle, build the needed cargo/equipment/fixture controls, resolve icons and labels, compute the initial projection, and apply the current snapshots.
4. Allow deferred container layout to settle and warm the real rendering path before dismissing loading. A hidden `Control` or a loaded `PackedScene` alone is not proof that first-visible texture/glyph/layout work has occurred. Verify warmup through the rendered test below.
5. Preparation must not register an open gameplay window, steal focus, flash the inventory over the loading screen, enable drag/drop, acquire an inventory edit session, or emit user-facing open/close events. Use a dedicated preparation path rather than calling ordinary Open followed by Close.
6. Preserve prepared controls through the intended Loading → InGame transition. The first unchanged opening should primarily show/focus the prepared view and enable interaction, without rebuilding the scene or full projection.
7. Keep preparation work on the Godot main thread. Batch expensive construction/binding across frames as needed so the loading animation and networking can progress; do not move Godot node access into `Task.Run`.

Use the existing async `network.SessionReady` path before the final readiness transition. Add an awaited preparation stage or extend initialization to support it explicitly; do not pass an async lambda into the current synchronous `Synchronize(Action)` and accidentally complete loading early.

`UiCanvas.OnWindowOpening` currently calls `InventoryMenu.Bind`, which unbinds and renders again. Precreating the scene is insufficient: make the matching prepared-view path reuse its current bindings/projection and enable interaction without repeating that full bind. Keep the normal refresh path for changed snapshots.

`synchronization.Activate()` currently runs before the existing celestial-readiness wait. Preserve network/world synchronization semantics while keeping player interaction gated. Do not assume snapshots are frozen while preparation yields.

## Ownership, freshness, and invalidation

Track preparation by session lifetime, controlled-ship/binding identity, and relevant inventory/equipment revisions. Check cancellation and binding identity after every await. Stale work must not publish readiness or touch a disposed view.

- If snapshots change during preparation, reconcile to the latest state before marking it ready. Coalesce updates; do not restart thousands of controls for every revision. Bound the total wait and report a preparation failure instead of hanging indefinitely.
- Keep structural preparation separate from snapshot freshness. An unchanged opening should reuse both; changed cargo should update the needed presentation without repeating cold construction.
- Preserve cleanup for disconnect, failed startup, leaving during loading, ship replacement, baseline replacement, and navigation teardown. A late completion from an old session must not activate a new one.
- Review `SetNavigationEnabled(false)` and `DiscardClosedInventory`: distinguish actual teardown from the loading-time input gate so a repeated "inactive" assignment does not destroy newly prepared UI.
- Preserve closed-window behavior: no drag callbacks/edit sessions, no orphan popups, no stale ship cargo, and no duplicate model/event subscriptions. Background refresh or dirty-state tracking must have a bounded cost.
- On an in-game ship/baseline replacement, rebuild under the appropriate transition/loading gate or prepare incrementally before making inventory interaction available. Never move an expensive synchronous rebuild to the next inventory key press.

At 4,000 occupied slots, simply moving first construction into loading may still leave a slow full rebind on opening or on every move. Profile projection, per-cell updates, and container layout separately. Reuse prepared projections when unchanged and apply bounded updates when changed. If full-grid controls cannot meet the acceptance budgets, use a visible-slot pool with overscan; model capacity remains 4,032 and all 4,000 items must remain accessible. Do not reduce the stress count or leave scrolling/tab selection as a new hitch to satisfy the opening metric.

## Implementation sequence

1. Capture the current cold-opening baseline with the stress fixture below, separating model seeding, preparation, opening, layout, and rendering. Keep the result as before/after evidence.
2. Refactor inventory creation/preparation so it is callable without gameplay navigation and returns an explicit readiness result. Retain the production view instance.
3. Integrate awaited preparation and progress into session loading. Add cancellation and stale-binding guards before enabling gameplay.
4. Make first opening reuse prepared presentation; optimize full-inventory refresh paths if the stress test exceeds the budgets.
5. Preserve/update the existing inventory lifecycle tests and add readiness ordering, failure, cancellation, and binding-replacement coverage.
6. Run the rendered stress test, then the process-isolated regression suite. Record hardware, build, renderer, measurements, and remaining limitations in this document.

## Test specification: full-load fixture

Proposed fixture name: `InventoryPreparationPerformanceTests`. Seed exactly **4,000 occupied slots** through production item-store APIs, before the timed UI measurements.

- Include multiple nonstackable equipment definitions and stackable resources/materials with varied names/icons. Use stack limits to create the requested number of stacks; verify the resulting occupancy rather than trusting quantities.
- Reserve two of the 4,000 occupied slots for partially filled stacks of the same resource or material. Their combined count must fit within that definition's stack limit. This makes a real merge possible.
- To avoid auto-merging during seeding, create the two partial stacks separately in a temporary container and transfer each into a different explicit empty inventory slot. Clean up the temporary container afterward.
- Assert `Occupied.Count == 4000`, `Capacity == 4032`, and 32 empty addresses before each independently timed scenario. Keep initial item IDs, per-definition quantities, revisions, and control/pool identities for correctness assertions.
- Seed a representative equipped ship/fixture layout separately from cargo, matching the real startup path. Initial cargo creation time must be reported separately and excluded from menu-open timing.
- For client trials, seed the authoritative host and let normal baseline replication populate the client before preparation. Direct client seeding would bypass the readiness path under test. For restored-session trials, restore a captured 4,000-occupied-slot state.
- Restore/reset the fixture outside measured windows between scenarios. A merge can reduce occupancy; do not keep repeating measurements against a progressively emptier inventory.

Exercise supported move, swap, and merge behavior through the normal interaction/transfer path.

## Test specification: deterministic readiness regressions

Extend the existing session and UI fixtures, keeping distinct failure paths independently diagnosable:

1. **Loading waits for prepared UI:** with a controlled incomplete preparation task, session state stays Starting, loading stays visible, and inventory/gameplay interaction remains disabled. Complete the task; activation occurs once.
2. **First opening reuses prepared work:** after preparation and before any player open request, capture the menu and prepared cell/pool identities. First opening of the unchanged snapshot creates no new inventory scene/cells and performs no full rebind. All 4,000 items remain reachable and displayed quantities are correct.
3. **Preparation has no interaction side effects:** no blocking-window registration, focus change, edit session, drag callback, visible popup, or flash over the loading overlay.
4. **Freshness:** modify inventory and equipment while preparation yields, and again while the prepared menu is closed. First opening reflects the latest revisions without cold reconstruction.
5. **Cancellation/failure:** cancel or fail before construction, during batching, and before publication. No activation, leaked subscriptions, or stale completion occurs; a fresh session can prepare successfully.
6. **Replacement:** replace the controlled ship/baseline while preparation is pending and after it completes. Never show the previous ship's cargo or enable its transfer controls. Cover host, client, and restored startup paths.
7. **Existing lifecycle cases:** retain menu/cell reuse, hidden unsubscribe behavior, popup cleanup, single close callbacks, and teardown assertions in `InventoryOpeningTests`.

If the renderer uses a bounded control pool, assert that the existing pool is reused; do not require one native control per allocated slot. Verify all logical items by scrolling/filtering and ID lookup, including items near the end of the inventory.

## Test specification: rendered performance and interactions

Use a separate frame-driven Godot process with the production renderer, theme, viewport scale, and loading overlay. Run a Release build outside the debugger on the user's development machine, and record its hardware/driver/configuration.

The current `HeadlessTestHost._Ready()` invokes NUnit synchronously on the engine main thread. Do not add a test that awaits real `ProcessFrame`/`FramePostDraw` inside that blocking runner. Use controlled yield callbacks for deterministic initialization tests and a dedicated process harness that advances actual engine frames for rendered acceptance. Existing `sMPGWM.Tests/ParallaxSystem/run_rendered_benchmark.ps1` illustrates process-based measurement, but inventory must exercise its real loading and presentation path.

For each trial:

1. Start a fresh process/session, seed the 4,000-slot fixture, and run preparation while loading is visible. Do not perform a warm-up gameplay open that would hide the first-open defect.
2. Finish loading. After a short fixed settling interval with no inventory opening, measure the **first actual inventory request** through the first completed rendered frame. Capture synchronous opening time, wall-clock frame intervals around the event, managed allocation delta, controls created, and full-bind count.
3. Close/reopen 30 times, with frames between operations. Report first-open separately from reopen p50/p95/max; never average the cold first opening into the warm samples.
4. Exercise moves into empty slots and back, swaps between unlike occupied slots, and merging the prepared partial stacks. Include visible and far-away logical slots; use normal UI/interaction mappings rather than timing only a direct store mutation. Assert success, conservation of quantities, correct item identity/location, revision advancement where applicable, and matching visible counts.
5. Scroll through the inventory, select Crafting and other populated tabs, search, and sort. Record frame impact; correctness must survive projection changes and empty-slot moves. Custom layout moves may leave the authoritative container revision unchanged, so distinguish visual arrangement from committed transfers.
6. Change cargo while closed, then open and verify freshness within budget. Reset the workload to 4,000 occupied slots before each independent measurement.

Run at least five fresh-process first-open trials per startup mode: host, joining client, and restored session. Avoid competing builds, debugger attachment, and parallel performance workloads. Do not rely on an offscreen/minimized window if the platform throttles its rendering; verify that real frames are being produced. Collect a no-open frame baseline under the same world load to distinguish UI cost from unrelated rendering stalls.

Proposed acceptance budgets:

| Measurement | Acceptance target |
| --- | --- |
| Preparation work slice | Approximately 4 ms main-thread work before yielding; report total loading cost separately. |
| First unchanged opening after preparation | At most 8 ms synchronous CPU work, with no scene/cell construction or full inventory rebind. |
| Subsequent unchanged openings | p95 at most 4 ms; maximum at most 8 ms synchronous CPU work. |
| First visible presentation | At most two 60 Hz frame intervals (33.4 ms) from the request to the first completed inventory frame. Keep normal gameplay aimed at 16.7 ms/frame. |
| Moves, swaps, merges, filtering, and scrolling | No UI-induced frame above 33.4 ms in the controlled benchmark; report operation CPU time and baseline frame timing separately. |
| Unchanged opening allocations | At most 64 KiB managed allocations; no inventory-capacity-sized projection/binding arrays recreated on every opening. |
| Correctness and stability | No lost/duplicated quantities, stale item interactions, orphan popups, duplicate subscriptions, or Godot lifecycle errors. |

These timing checks belong in the explicit rendered performance run. Ordinary CI should enforce deterministic readiness and reuse guarantees without brittle hardware-specific timings. Performance failures must retain raw measurements and fail the performance command, not become log-only warnings.

Write machine-readable results and stdout/stderr under `sMPGWM.Tests/TestResults/inventory-preparation/`: occupied/allocated counts, cold/warm status, build/renderer/hardware, preparation duration, per-open/per-operation samples, allocation deltas, node-creation counts, and frame intervals. Headless results alone cannot satisfy rendered acceptance.

## Validation and completion

Existing regression command:

```powershell
python tools/run_tests.py
```

Implement and document a dedicated rendered command, for example `tools/run_inventory_preparation.py`, with the 4,000-occupied-slot scenario. This proposed command does not exist yet. It should stage isolated test data, propagate failures, time out stalled runs, and clean up only its own verified staging path.

Any added test-only code in `sMPGWM.Game` must carry the required unique `TEST-SUPPORT`/`TEST-SUPPORT-CLASS` markers and identify its consuming tests or script. Keep test-only seeding and counters out of shipped gameplay paths where practical.

Completion requires the first real opening after host/client/restored loading to meet the preparation contract, the rendered 4,000-slot opening and interaction test to pass, and the full regression suite to pass. Attach before/after evidence. Do not mark the work complete merely because subsequent opens are fast or because the loading screen is hidden before deferred UI work has finished.
