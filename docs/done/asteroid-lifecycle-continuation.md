# Asteroid lifecycle continuation: 8.1–8.6

Status: core lifecycle refactor implemented and regression-validated; stage 8.6 full mixed/rendered performance acceptance remains open. See final evidence below. Prepared 2026-12-05.

## Objective and authority

Refactor asteroid lifecycle ownership into an explicit, testable foundation for future features. The user considers this a high-priority architectural task, not a low-priority cleanup. Preserve the runtime improvements already implemented for review findings 1–7. Post-initialization performance is critical: 60 FPS simulation/rendering and stable 30 Hz host-authoritative networking for typically 5, at most 10 players.

This document is the handoff requested after implementing 1–7. Its creation does not implement 8.1–8.6. A successor asked to continue implementation should follow the stages below and record completed stages, validation, and remaining work here.

Read `AGENTS.md` first. Use C#/Godot 4.7.2 conventions, one primary type per file, matching namespaces, `var` where practical, straightforward loops instead of LINQ, reusable arrays/buffers, and minimal useful comments. Network payloads remain positional arrays/scalars with numeric references. Do not introduce legacy adapters, migrations, deprecated aliases, or parallel permanent implementations. Mark test-support code added to `sMPGWM.Game` with the required unique IDs and consuming tests; test-project code needs no such markers.

## Starting point: use the user's upcoming commit

- Workspace: `C:\Users\lober\Documents\Godot\sMPGWM`.
- HEAD when this plan was drafted: `deb9ce1c318b8f09d85768c189ef8aafb0436243`. This is a historical reference, not the implementation baseline for the next context.
- The user explicitly intends to commit the completed work before proceeding. At continuation, run `git log -5 --oneline` and `git status --short`, identify that commit, and record its hash here. Its hash is not yet known; do not assume the draft-time HEAD includes fixes 1–7.
- Original review compared against `82dc3e98bc3c3bdc30acc57ea7d287eb977c1587`. Do not reset to it: it predates the asteroid rework.
- At drafting, improvements 1–7 were uncommitted, including untracked production partials, tests, and `.uid` files. The upcoming commit should include those files and this plan. Verify their presence in the chosen baseline rather than assuming they are still uncommitted. Preserve any subsequent user edits.
- Do not silently commit, discard, or overwrite the user's working tree. Retain a reproducible source snapshot/hash for before/after performance comparisons, including untracked source.
- The selected `config.cfg` is context, not a request to change developer reveal or gameplay tuning.

## Completed work to preserve

| Review item | Current implementation |
| --- | --- |
| 1: bounded admission | Shared per-world idle-frame row/time budget; sliced client validation/staging/publication and host preparation/regeneration. Saves read the complete active field state during staged regeneration. |
| 2: pool preparation | `EnsureCapacity` creates complete collision-node capacity and reserves pool collections. Host loading waits for initial cache demand and demanded-field readiness. Later exploration may expand the pool within the budget. |
| 3: transfer fairness | Per-peer round-robin field service; acknowledgement timeout begins after final baseline transmission or synchronization barrier, not while queued. |
| 4: identity | Constant-time instance-to-slot lookup, including removal and reordered readmission. |
| 5: queries | Readiness margin cached per physics frame/tick/entity count; reusable candidate deduplication; peer interest cached by ship presence, chunk, and field-index revision. |
| 6: serialization | Reusable flat mining payloads, exact decimal-bit scalar encoding, incremental baseline collector, shared immutable arrangement views, live mining state encoded per outgoing chunk. Compatibility protocol is 30. |
| 7: index removal | Remove only the field's chunk memberships and delete empty buckets. |

Field visibility remains atomic despite per-row native work: `AsteroidPool` retains a raw RenderingServer canvas item per field. `PublishField`/`HideField` toggle that group; pooled body node hierarchy and native physics identities remain unchanged. `AsteroidBody` restores its rendering parent on canvas entry, including initial tree attachment and reentry. Release/cancellation hides the field; disposal frees group RIDs. Preserve this behavior or prove an alternative with the rendered regression test.

Limits remain explicit: the budget is cooperative, not a hard real-time preemption mechanism. Full collision prewarming uses more memory than lazy shapes. Pool growth beyond initial cache demand and RPC marshaling can still allocate. No new sustained rendered FPS benchmark was established by the 1–7 changes.

Current relevant configuration:

```ini
[asteroids]
max_instances_per_field = 4096
regeneration_delay_seconds = 600
layout_variant_count = 4
preparation_budget_ms = 1.0
pool_retention_seconds = 3.0
max_bodies = 212992
max_shapes = 3407872
layout_memory_bytes = 268435456
admission_rows_per_frame = 128
transfer_chunks_per_tick = 2
```

Body/shape limits are ceilings, not full startup allocation targets. Current user configuration uses a large universe and developer reveal. Use isolated benchmark settings and report them explicitly; do not lower production limits or disable collisions to obtain a passing result.

## Read these implementation areas first

All production paths below are under `sMPGWM.Game/Scripts/`.

| Area | Files and responsibilities |
| --- | --- |
| Field data | `AsteroidSystem/AsteroidFieldRuntime.cs`, `AsteroidFieldArrangementBank.cs`, `AsteroidFieldLayout.cs`, `AsteroidMiningState.cs` |
| Residency and jobs | `WorldSystem/GameWorld.Asteroids.cs`, `GameWorld.AsteroidWork.cs`, `GameWorld.AsteroidStartup.cs`, `GameWorld.Loot.cs` (`_Process`) |
| Client admission and queries | `WorldSystem/GameWorld.AsteroidAdmission.cs`, `GameWorld.AsteroidDiscovery.cs` |
| Mining and persistence | `WorldSystem/GameWorld.Mining.cs`, `GameWorld.Restoration.cs` |
| Native ownership | `AsteroidSystem/AsteroidPool.cs`, `AsteroidBody.cs`, `AsteroidShipClearance.cs` |
| Peer protocol | `NetworkSystem/NetworkManager.Asteroids.cs`, `AsteroidSystem/AsteroidFieldAdmissionProgress.cs`, `AsteroidFieldAdmissionHistory.cs`, `AsteroidFieldProtocol.cs` |
| Serialization | `AsteroidSystem/AsteroidBaseline.cs`, `AsteroidBaselineCollector.cs`, `AsteroidBaselineCodec.cs`, `AsteroidMiningCodec.cs`; `NetworkSystem/Compatibility.cs` |
| Startup and movement | `GamePlaySystem/GameSessionFactory.cs`, `GameplaySimulation.cs`, `NetworkSystem/SynchronizationCoordinator.cs`, readiness callers in `NetworkManager.cs` |

Use `rg` to enumerate consumers before changing exposed properties or methods. Include sensors, scanner HUD, mining hit decoding, spawn clearance, restoration, and script-based verification fixtures.

`docs/plans/asteroid-fields.md` records feature intent and historical evidence, but parts of its implementation summary and capacity numbers predate 1–7. Current source/configuration takes precedence for present behavior; historical measurements are not measurements of the current working tree.

## Architectural problem still present

`AsteroidFieldRuntime` combines `Resident`, `Synchronized`, `Retiring`, `PreparedSlots`, `RetirementSlot`, `RegenerationSlot`, generation/revision/deadline, and a pending mining buffer. World dictionaries, sets, queues, and counters also describe lifecycle state. Host/client admission mutate related state through different paths. Peer protocol objects add another set of installation/synchronization booleans and cancellation ownership.

One concrete issue to eliminate: `ContinueAsteroidRegeneration` incrementally redirects `_asteroidRecords`, `_asteroidSlots`, and `_asteroidMining` before swapping `field.Records`/`field.Mining` at completion. Saves deliberately read the old field arrays; networking explicitly skips regenerating fields. This is safe only while every reader respects the guards. The new design should make mixed active/pending state inaccessible by construction, rather than adding more guards.

Client installation also publishes internal dictionary entries progressively while readiness is false. Cancellation must remove only that operation's ownership. A queued retirement or stale continuation must never remove a newer admission using the same numeric IDs.

Keep descriptor/data lifetime, world/native residency, generation replacement, and per-peer transfer/synchronization distinct. Do not collapse their combinations into one giant enum.

## 8.1 — Define lifecycle invariants and transition contracts

Before moving code, inventory every writer of field state, world indexes/queues, pool leases, and peer admission flags. Record a transition table with trigger, authority, required identity, legal execution boundary, owned resources, completion event, and cancellation behavior.

Required invariants:

1. A field exposes exactly one complete active logical generation. Pending work is separately owned and cannot leak through active lookup, snapshots, or network publication.
2. Readiness is derived from completed native admission and the relevant synchronization barrier. A descriptor, allocated shell, installed baseline, visible field, and gameplay-ready field are different facts. Prepared colliders can exist before residency/readiness, and retiring colliders disappear incrementally; do not assert that a native body exists if and only if a field is resident.
3. Instance resolution remains O(1), and `(field ID, generation, slot)` references reject stale generations. Preserve existing per-caller readiness semantics unless intentionally changed and tested.
4. Every pending operation has an ownership token. Client identity includes session/subscription epoch; native ownership also distinguishes reused shells. Check ownership after every asynchronous yield and before commit/cleanup.
5. Cancellation is idempotent and only releases resources owned by that operation. Removed fields cannot be republished by queued jobs; world clear/replacement invalidates old continuations.
6. Native body/shape mutation occurs at the safe idle boundary. Rendering-only hide may occur from callbacks without mutating physics. Preserve native teleport-history handling elsewhere in the game.
7. World lifecycle work shares one per-world engine-frame budget; multiple callbacks in the same frame cannot reset it. Network transfers retain their separate 30 Hz chunk budget. Readiness remains blocked until complete, without blocking unrelated ready fields.
8. Mining changes during transfer are caught up before the synchronization barrier. Continuous dirty traffic cannot starve another field's baseline.
9. Arrangement buffers shared by trusted baseline views are immutable and remain alive for their readers. A read-only wrapper is not permission to mutate the underlying array.
10. Atomic visual publication, pooled shell reuse, collider coverage, first-depletion regeneration timing, deterministic mining seeds, and ore conservation remain unchanged.

Acceptance: a concrete transition/invariant table and characterization tests for ambiguous current behavior. Resolve contradictions explicitly rather than preserving accidental behavior through compatibility flags.

## 8.2 — Separate active and pending generation ownership

Introduce a field-owned active generation view and a separately owned pending replacement. Exact type names are implementation choices; keep ownership concrete and avoid a generic framework.

- Active state bundles arrangement identity, generation, mining storage, revision, and deadline coherently. Mining remains mutable within the active generation; immutable arrangement data stays separate.
- Prepare replacement mining state in reusable storage without redirecting active readers row by row.
- Use one stable identity index mapping instance IDs to field/slot ownership. Resolve the current active arrays through the owner instead of maintaining several independently rewritten authoritative dictionaries.
- Route save capture, sensors, mining, and network reads through explicit active-state APIs. Distinguish a snapshot copy from a borrowed immutable arrangement view.
- Publish replacement ownership at a small, bounded commit boundary. Do not replace today's sliced work with an O(field-size) dictionary rebuild or visibility loop at commit.
- Retain bounded memory and buffer reuse. Avoid fresh per-generation object graphs or ref-count machinery unless an actual retained-reader lifetime requires it.

Acceptance: saves and ordinary lookups never observe mixed generations at any preparation cursor; stale selections remain invalid after buffer reuse; removal/reentry with sparse or reordered IDs still resolves in O(1); warmed regeneration reuses storage.

## 8.3 — Centralize world lifecycle transitions and budgeted jobs

Create one owner for world lifecycle mutations. Keep `GameWorld` as a facade where useful. A small coordinator plus field-owned work cursors is preferable to a general-purpose scheduler.

- Define explicit native residency states, such as dormant, preparing, resident, and retiring. Model generation replacement as a separate pending operation where necessary; dormant fields can regenerate logically without becoming native residents.
- Route demand changes, initial cache prewarming, client installation, replacement, cancellation, and retirement through transition methods.
- Make queue/set membership derived indexes maintained by that owner. Avoid exposing writable runtime objects or allowing callers to independently update state and queue membership.
- Retain one row/time budget across jobs per engine frame. Check for starvation between retirement, replacement, required admission, and speculative prewarm; specify priority/fairness deliberately.
- Keep native pool APIs narrow: reserve/prepare a binding, publish/hide a field, release owned bindings, dispose. Rendering readiness and physics ownership must remain distinguishable.
- Preserve outside-tree preparation semantics used by loading/tests without adding test-only production behavior. Real-frame tests must verify the live scheduler.

Acceptance: transition methods are the sole lifecycle writers; repeated callbacks respect the shared budget; cancellation at each cursor is safe; pressure/reentry does not double-release shells or leave stale queue entries; one slow field does not stop unrelated gameplay.

## 8.4 — Model peer admission separately

Keep host outgoing and client incoming protocol state distinct from world residency. Replace overlapping booleans with small explicit transition models where useful, not a combined host/client/world enum.

- Document outgoing phases: queued/transmitting baseline, awaiting installation, sending catch-up, awaiting synchronization acknowledgement, ready, cancelled/replaced.
- Document incoming phases: collecting, queued/installing, installed/awaiting barrier, ready, cancelled/replaced.
- Identity checks precede side effects. Duplicate/stale begin, chunk, delta, acknowledgement, leave, and regeneration events cannot reopen obsolete admissions.
- Preserve round-robin service and cached spatial interest. Timeouts measure an outstanding acknowledgement, not time spent waiting for transfer service; dirty sends must not indefinitely renew an acknowledgement timeout.
- Make the coordinator/protocol boundary explicit: request admission with an ownership token, receive owned completion/cancellation, then advance protocol state. Neither layer directly edits the other's flags.
- Keep flat reusable scalar payloads and shared immutable arrangements. Preserve live chunk mining plus dirty catch-up semantics; do not accidentally assume every baseline mining row was captured at one revision.
- Keep protocol 30 if the wire contract is unchanged. If a wire change is necessary, bump compatibility and update all endpoints/tests directly; no fallback decoder.

Acceptance: duplicate/reordered application messages, stale epochs, replacement during installation, late join while mining, leave/reenter, and teardown all converge or cancel safely. Local native residency cannot substitute for peer acknowledgement.

## 8.5 — Migrate paths and remove redundant state

Make reviewable, independently validated changes in this order:

1. Active/pending ownership and read APIs, then host demand/admission.
2. Client admission and its cleanup, using the same world transition owner.
3. Regeneration and save capture, preserving active snapshots throughout staging.
4. Peer protocol transitions and callbacks.
5. Retirement, world clear, disconnect/reconnect, and session replacement.
6. Delete replaced booleans, counters, duplicate indexes, dead methods, and unused parameters. For example, check whether `NextVariant` still needs its unused `generation` argument.

This sequence refines the conceptual stages above; do not maintain two production lifecycle systems between completed steps. Tests and call sites move with each change. Add assertions at transitions, not expensive whole-world validation every tick. Use separate files for new types and retain Godot `.uid` files where appropriate.

Acceptance: a final writer/consumer audit demonstrates one owner per lifecycle fact, no obsolete transition paths, and no new steady-state allocations from abstractions, delegates, iterators, or logging.

## 8.6 — Regression and performance acceptance

### Prior validation, with exact limits

The preceding implementation reported a clean final build; 1,363 regular .NET tests; a 984-case Godot suite; then 29 focused Godot tests and a rendered pixel regression after the final rendering-gate change. Ten-player ENet validation passed the network changes; a subsequent three-player run passed after the rendering gate. The last rendering-only `HideField` safety adjustment was rebuilt successfully. Do not present these as a single full-suite run of a future refactor.

Local reports, if retained:

- `sMPGWM.Tests/TestResults/asteroid-runtime-refactor-network.json`
- `sMPGWM.Tests/TestResults/asteroid-runtime-refactor-render-gate-network.json`
- `sMPGWM.Tests/bin/Debug/net8.0/godot-results.xml`
- `sMPGWM.Tests/bin/Debug/net8.0/asteroid-render-results.xml`

Test-result directories are disposable and reports can be overwritten. Preserve new evidence with source/configuration identity when comparing results. Historical ENet results do not establish Steam multi-account behavior.

### Tests to preserve and extend

- `WorldSystem/AsteroidRestorationTests`: complete old snapshots during staged regeneration, boundary/invalid-hull safety, cancellation during validation/publication/native preparation, retirement, and same-engine-frame budget sharing.
- `WorldSystem/AsteroidQueryTests`: identity lifecycle, shared chunk memberships, cache invalidation, warmed allocation-free queries.
- `WorldSystem/AsteroidStartupTests`, `AsteroidPoolTests`, `AsteroidShipCollisionTests`: loading targets, cancellation, complete shape capacity, shell/collider reuse.
- `NetworkSystem/AsteroidTransferSchedulingTests`, `AsteroidFieldAdmissionProgressTests`, `AsteroidFieldAdmissionHistoryTests`: fairness, acknowledgement timing, stale identities.
- `AsteroidBaselineCollectorTests`, `AsteroidBaselineCodecTests`, `AsteroidMiningCodecTests`: duplicate/count validation, exact encoding, warmed reusable codec allocations.
- `AsteroidRenderingTests`: pixel-level hidden staging, atomic publish, suppression/hide, reuse, tree reentry, stable body RIDs/hierarchy.
- Existing movement/teleport, sensor/HUD, discovery/map, mining/loot, and restoration tests affected by changed readers.

Add table-driven transition tests and cancellation/failure injection at every owned boundary. Include two rapid replacements, remove while queued for regeneration, world clear while awaiting a frame, stale cleanup after same-ID reuse, mined-out slots, and dirty traffic during baseline/catch-up. Avoid tests that merely mirror private implementation fields.

Synchronous NUnit fixtures do not advance engine frames. `Support/SynchronousAsteroidPreparation` scopes elapsed-time relaxation for tiny sensor setup; do not weaken the production budget to satisfy them. Keep actual-frame and rendered tests for scheduler/visibility guarantees. Godot integration timeout is now 180 seconds with last-started-case diagnostics: the full suite took approximately 95 seconds, including startup/custom checks, exceeding the old 90-second limit through cumulative work rather than a hang.

### Commands

Run from the repository root. Build before testing changed source, and serialize builds with tests that lock Windows output DLLs. Allow full validation near completion; use relevant subsets while iterating.

```powershell
dotnet build sMPGWM.Tests/sMPGWM.Tests.csproj --verbosity minimal
python tools/run_tests.py --no-build
python tools/run_asteroid_slice.py --players 5 --report sMPGWM.Tests/TestResults/asteroid-lifecycle-5.json
python tools/run_asteroid_slice.py --players 10 --report sMPGWM.Tests/TestResults/asteroid-lifecycle-10.json
python tools/run_mining_loop.py
```

To isolate Godot fixtures, set `SMPGWM_GODOT_FIXTURES` to semicolon-separated fully qualified class names and run the headless `GodotIntegrationTests` wrapper. Clear that environment variable before a full run. Run `GodotIntegrationTests.AsteroidFieldsPublishAtomicallyAndPreserveRenderingOnReuse` explicitly after rendering/pool changes. Check current test names and script `--help` before invoking them.

### Performance prerequisite: repair stale instrumentation first

Static inspection during handoff found that `tools/run_asteroid_performance.py` still injects timing declarations by matching the old whole-field clearance/commit block. That block was removed by 1–7, while a later replacement still inserts a `GD.Print` referencing `perfCommitStart` and `perfValidated`. The script can therefore stage code with undefined timing variables. This was not executed or repaired in this documentation-only turn.

Repair the benchmark instrumentation against the current lifecycle before using it as a baseline. Require expected replacement counts or replace fragile string injection with explicit, correctly marked instrumentation. Audit the other staging fixtures for direct runtime-field accesses and old lifecycle assumptions as part of the refactor. Never remove validation or silently skip unmatched instrumentation to make a run pass.

After repairing and checking the harness, useful native-load entry points are:

```powershell
python tools/run_asteroid_performance.py --output sMPGWM.Tests/TestResults/asteroid-lifecycle-native --players 10 --fields-per-region 3 --cycles 3
python tools/run_performance_matrix.py --help
```

Extend the workload if necessary; existing scripts do not automatically prove every scenario below. Capture comparable before/after source snapshots on the same machine and settings. Run 5- and 10-player workloads with repeated crossings, separated residency, simultaneous regeneration, sustained mining, join/reentry, and capacity pressure. Include rendered host and rendered-client coverage; exclude initialization and a documented warmup, then collect at least 180 seconds per steady workload and repeat comparison runs.

Record direct frame/physics-step distributions, publication/arrival intervals, lifecycle phase times, admission queue/wait duration, readiness stalls, allocation rate/GC pauses, native bodies/shapes, retained memory/high-water capacity, and network traffic. Separate steady-state, streaming, and regeneration samples. Godot cached performance monitors are not independent per-frame timings; codec zero-allocation checks do not imply zero-allocation RPC.

Acceptance is stable 60 FPS/30 Hz behavior without a material regression against the same-workload baseline, no new warmed bookkeeping/codec allocations, no starvation or missing-collider entry, bounded memory/native counts, and explained outliers. Establish numerical comparison tolerances from the baseline before evaluating the refactor; do not invent passing measurements or label the 1 ms cooperative budget a guaranteed maximum frame duration.

## Completion and handoff updates

For each completed stage, record its implementation, affected ownership contracts, checks run, and unresolved limitations in this file. At completion, provide the transition model, changed public/read APIs, final validation/evidence paths, performance comparison and limitations, and the obsolete state removed. If interrupted, record the exact next action and current dirty-tree ownership so another context can continue without reconstructing the conversation.

Suggested fresh-context prompt:

> Implement the high-priority asteroid lifecycle refactor in `docs/plans/asteroid-lifecycle-continuation.md`, stages 8.1–8.6. Read `AGENTS.md` and the current working tree first. Identify and use the user's commit containing the completed fixes for review items 1–7 as the baseline, and preserve any later uncommitted changes. Start with lifecycle invariants and active/pending generation ownership, then migrate the world coordinator and separate peer admission state. Complete the documented regression/performance checks and keep the plan updated with progress and evidence.


## Implementation progress ? 2026-12-05

Baseline: `0e921273f65683b130b4f671c00a823c2ebd6312` (`asteroid rework clean up`), initially clean working tree. Stages 8.1?8.6 remain incomplete.

Implemented a narrow ownership correction in client admission: continuation and cleanup require both the captured pool and the exact installed field object to remain current. Removal during a yielded installation now cancels the obsolete continuation, and obsolete cleanup cannot remove a replacement field in the same pool. `RemovedAdmissionCannotResumePublication` verifies removal during publication and subsequent successful readmission.

Validation: test project builds with zero errors and one existing nullable warning in GameSessionFactoryTests.cs:151. Focused GodotIntegrationTests run with AsteroidRestorationTests and UniverseWorldTests selected passed all three wrapper tests (18 seconds). These results do not establish full regression or performance acceptance.

### Universe applicability review

- UniverseGenerator.Generate builds local collections and returns a complete manifest synchronously. Its local staging already follows the pending/active separation principle; asteroid regeneration buffers and peer admission phases do not directly apply to this one-shot generator.
- GameWorld.InstallUniverse previously assigned Universe before constructing celestial runtimes and indexes. It now prepares those arrays and the spatial index locally before publishing them together. Replacement remains explicitly prohibited; no migration or compatibility behavior was introduced.
- HostUniverseSetup.Refresh generates previews synchronously on seed/option changes. Cooperative preparation or background computation could improve responsiveness for large universes, but needs measured generation/packing costs, deterministic output checks, and an ownership epoch if asynchronous preview work is introduced. No asynchronous preview change was made.
- Universe runtime residency already uses a dedicated UniverseChunkCoordinator and cached residency arrays. Shared frame budgeting should be considered for costly native admission, rather than automatically applying asteroid pool states to logical celestial residency.

Next action: finish the writer/transition inventory for 8.1, then replace the three asteroid instance dictionaries with a stable field/slot ownership index and introduce coherent active/pending generation storage. The existing per-row regeneration dictionary rewrites remain and must be removed before claiming 8.2 complete. Coordinator migration, protocol transition models, instrumentation repair, full regressions, and comparable performance workloads remain outstanding. Current uncommitted changes belong to this implementation attempt: GameWorld.AsteroidAdmission.cs, GameWorld.Universe.cs, AsteroidRestorationTests.cs, and this plan.


## Continuation implementation ? 2026-12-05

### Ownership and transition inventory (8.1)

| Trigger / authority | Required ownership | Boundary | Transition owner and resources | Completion / cancellation |
| --- | --- | --- | --- | --- |
| Initial host population | Validated descriptor, slot-stable bank | Startup idle | PublishAsteroidField owns field registry, instance-owner index, chunk membership, owned deadline entries | Logical generation installed; rollback removes only its index entries |
| Host demand / startup preload | Current field object; unique native lease | Shared idle-frame budget | GameWorld.AsteroidLifecycle: request queue, BeginAsteroidPreparation, pool bindings | CompleteAsteroidPreparation publishes canvas and native residency; release cancels queued preparation |
| Client baseline installation | World epoch, pending per-field operation ID, cancellation from session/subscription owner; pool and field identity after publication | Validation/index/native rows share idle budget | InstallAsteroidFieldAsync owns pending operation and staged arrays; native transition methods own residency | LogicalInstalled gates readers until full identity installation; native completion precedes peer barrier; remove/clear invalidates operation |
| First depletion / host | Current field and generation | Mining step; hide-only callback then idle release | Active mining state/revision/deadline; priority queue carries field object | Deadline is first depletion; removed/reused numeric field cannot inherit old deadline |
| Deadline / host replacement | Current field object and preallocated pending generation | One row per scheduler dispatch, constant-time commit | BeginReplacement, PendingGeneration, AdvanceReplacement, CommitReplacement | Active reference switches only after all pending rows; stale queued field is discarded |
| Residency expiry / removal | Field object and native lease | Hide immediately; owned release at idle | ReleaseAsteroidField plus retirement queue | Every release checks lease; removed IDs can be reused without old retirement releasing new bindings |
| World clear | World epoch invalidation | Existing world teardown boundary | ClearAsteroids owns pool disposal and all derived indexes/queues | All older async validation/install/capacity continuations reject old epoch or pool |
| Outgoing peer admission | Peer/session + field/generation/subscription epoch | 30 Hz transfer budget | AdmissionProgress phase model, immutable baseline arrangement and dirty set | Queued ? Transmitting ? AwaitingInstallation ? CatchingUp ? AwaitingSynchronization ? Ready; cancellation terminal |
| Incoming peer admission | Captured incoming object/session/generation/epoch | RPC collection; idle installation and barrier | IncomingAdmission phase model and world cancellation token | Collecting ? Queued ? Installing ? AwaitingBarrier ? Synchronizing ? Ready; duplicates cannot advance or reopen cancelled state |

Readiness remains `Resident && Synchronized`, independent of logical installation and pending generation work. Prepared colliders precede residency; retirement releases colliders incrementally. Snapshot APIs copy active mining values; trusted baseline arrangements borrow immutable bank arrays. Selected targets retain generation as well as object identity because both mining buffers and arrangements are reused.

### Implementation (8.2?8.5)

- `AsteroidGenerationState` owns coherent arrangement/mining/generation/revision/deadline/variant state. Each authoritative field preallocates two states and mining buffers. Pending row preparation never modifies active indexes. Commit swaps two references, without a field-sized dictionary rebuild. Arrangement bank construction enforces slot identity across variants.
- One `Dictionary<long, AsteroidInstanceOwner>` replaces independent record/mining/slot dictionaries. Read APIs are `GetAsteroidMiningState`, `TryGetAsteroidMiningState`, `AsteroidInstanceCount`, existing generation-qualified identity APIs and snapshot capture. Sensors, scanner, networking, tests, and mining fixture were migrated directly. Removed unused NextVariant generation argument.
- `GameWorld.AsteroidLifecycle` is the world-owned native coordinator partial, not a second scheduler or standalone framework. NativeState replaces independently writable Resident/Retiring flags. Retirement, regeneration, and admission rotate per row, including within-class field queues; speculative prewarming runs only when no lifecycle work can progress. One engine-frame budget remains shared by callbacks. Outside-tree preparation retains its existing call-scoped behavior.
- Peer state is separate from native residency. Premature acknowledgements, duplicate barriers, stale interest/begins and obsolete async completion are rejected. Timeout starts with an outstanding acknowledgement and dirty sends cannot renew it. Wire protocol stays 30.
- Pending client index entries remain private until LogicalInstalled. Removal during validation invalidates an operation before field publication; world clear invalidates its epoch. Cancellation uses owned retirement rather than an independent cleanup loop over arbitrary native IDs.
- Native publication remains a single field canvas toggle. Pool body/shape hierarchy and native IDs remain unchanged.

### Additional universe findings

The universe chunk coordinator now stages all input chunk coordinates before committing its position history. An invalid later observer can no longer poison change detection for the next valid update; regression coverage exercises valid ? invalid ? valid. Existing asteroid universe-layout generation already builds local arrays and checks cancellation before return; GameFlowManager checks navigation/session ownership after await. Synchronous Compose/Distribute/record materialization, preview packing, and client universe regeneration remain candidates for profiling and bounded work. Manifest arrays also deserve a separate immutable ownership contract; this change does not redesign the manifest wire format or preview UI.

### Validation in progress / limits

Initial focused integration and protocol checks passed (28 .NET wrapper/unit tests). The full suite, final focused checks, ENet/mining scripts and repaired benchmark are being run; final results below supersede these intermediate numbers. The previous progress section is historical and does not describe the current implementation.

Logical removal still performs a field-sized managed identity-index removal; native cleanup is sliced and ownership checked. The coordinator is a GameWorld partial and public mining state objects retain the preexisting mutable state API; only lifecycle transitions are centralized. These limits must not be described as a hard per-frame time guarantee. Performance acceptance requires measured evidence, not the structural refactor alone.


### Regression evidence

- `dotnet build sMPGWM.Tests/sMPGWM.Tests.csproj --verbosity quiet`: success; preexisting CS8602 warning in GameSessionFactoryTests.cs:151.
- `python tools/run_tests.py --no-build`: all groups passed, 70 + 56 + 1,259 = 1,385 .NET cases. Its engine run passed 986 Godot cases in 89.4 seconds, and rendered asteroid publication passed. This run preceded the final cancellation/validation audit adjustments.
- After those adjustments: 35 focused .NET wrapper/unit cases passed (including rendering), then the final restoration/lifecycle run passed 26 engine cases after bank mismatch validation; a separate same-ID replacement/obsolete-cleanup engine regression passed after being added. Full-suite historical XML was overwritten by focused wrappers; `TestResults/remaining/results.trx` retains the full wrapper result.
- `python -m unittest discover -s tools -p 'test_run_asteroid_performance.py'`: harness checks pass (five cases after the evidence-overwrite guard was added).
- Five-player ENet slice passed initial and late join, records/digests, active colliders, regeneration, reentry and teardown: `sMPGWM.Tests/TestResults/asteroid-lifecycle-5.json`.

Regression additions include generation-buffer reuse and warmed allocation checks, complete ordinary lookups at regeneration cursors, invalid bank/active arrangement rejection, phase-specific cancellation, validation/capacity removal and world-clear cancellation, partial preparation failure recovery, unrelated admission during large retirement, and sparse/reordered same-ID replacement while an obsolete installer is suspended.

- Ten-player ENet slice passed the same join/collider/regeneration/reentry/teardown checks: `sMPGWM.Tests/TestResults/asteroid-lifecycle-10.json`. Both reports record isolated small-universe settings and three-second regeneration; production configuration was not changed.
- `python tools/run_mining_loop.py`: PASS, 65 ore, both beam colors, initial/late replication, automatic pickup, ownership, whole-field regeneration, and stale-generation rejection. Logs: `C:/Users/lober/AppData/Local/Temp/mining-loop-j014ddsb`.
- Final same-ID replacement regression passed inside Godot after its addition. Final production build succeeded; no production changes followed the functional network runs.

### Final writer audit

The instance owner index is written only on logical installation/removal/clear, never during regeneration. Active state ownership switches only in CommitReplacement. NativeState and NativeLease are written by field transition methods called through the lifecycle coordinator. Its preparation/resident/retirement collections are derived indexes. Native release checks the binding lease. Deadlines retain field object identity; stale removed fields cannot regenerate a replacement with the same numeric ID. Pending client admission IDs are inserted before the first yield and removed only by their owner or explicit removal/clear. Protocol transitions do not write native residency, and native completion does not imply peer acknowledgement. No old record/mining/slot dictionaries or independently writable Resident/Retiring flags remain.


### Native benchmark evidence (component scope)

Repaired `run_asteroid_performance.py` instruments narrow pool methods with exact-match assertions and value-type timing scopes. It supports explicit warmup/duration, archived baseline roots, fresh evidence directories, and source/configuration SHA256 manifests plus ZIP snapshots. Frame intervals use Stopwatch; cached Godot monitors are separately labelled. `summarize_performance.py` now bases the 180-second completion flag on measured ready-gated duration, covered by eight passing Python tests.

The comparison is Debug, headless, one field per observer at a preset single-layer maximum of 750 asteroids per field, 10-second warmup, 180-second steady sample, and one regeneration cycle. Baseline is archived commit `0e921273f65683b130b4f671c00a823c2ebd6312`; current is a frozen source snapshot. Workloads run sequentially after functional tests finish. The user's preexisting editor remains running; no claim of an otherwise idle machine is made. Exploratory smoke and an interrupted overlapping run are excluded.

Before inspecting current results, diagnostic tolerances were recorded in `TestResults/asteroid-lifecycle-native-comparison.json`: frame-interval p99 within baseline +0.5 ms, StepAsteroids p99 within max(1.25?baseline, baseline+0.02 ms), zero measured StepAsteroids allocations, unchanged body/shape counts, and investigation of regeneration time above 1.5?baseline. These single-baseline diagnostic bounds are not repeatability or full stage-8.6 acceptance criteria.

Five-player pair: both 180.009 seconds / 10,800 samples. Frame p99 16.7666 ? 16.7542 ms; maximum 17.0861 ? 16.9363 ms. StepAsteroids p99 0.0276 ? 0.0272 ms, measured allocations zero in both. Native counts remain 3,750 bodies / 60,000 shape nodes through regeneration. Regeneration readiness 7.1830 ? 7.1998 seconds. No diagnostic threshold exceeded. Reports and source archives: `TestResults/asteroid-lifecycle-baseline-5-final` and `TestResults/asteroid-lifecycle-current-5-final`.

Remaining performance scope: these native measurements do not measure transport, rendered frame rate, sustained weapon/mining activity, repeated boundary crossings or deliberate capacity pressure. Existing rendered performance-matrix instrumentation still matches current source, but its separated-field sample covers steady residency/firing only. Late join is before its sample gate. Its minimum repeated baseline/current 5/10-player rendered-host/rendered-client matrix is 16 runs (48 minutes of samples plus loading), and additional workload extensions are needed for all planned scenarios and per-field queue waits/complete RPC traffic. Functional ENet, mining, and pixel regressions are separate evidence and cannot substitute for that matrix. Stage 8.6 remains partially validated.


### Follow-up performance tooling and remaining acceptance work

`run_performance_matrix.py` now accepts `--source-root` and `--source-revision`. It stages selected production/assets/configuration with the current harness fixtures, retains separate source/harness identities and patches, and imports assets with checked exit status when an archive lacks import cache. Nine source/import tests, eight summary tests and five native harness tests pass (22 total). No full matrix run is claimed from those unit tests.

The next comparison command for an archived baseline is:

```powershell
python tools/run_performance_matrix.py --source-root <baseline-archive-root> --source-revision 0e921273f65683b130b4f671c00a823c2ebd6312 --output <fresh-baseline-output> --players 5 10 --repeats 2 --seconds 180 --scenario firing --weapons 9 --weapon-rate 15 --asteroids fields --field-separated --render-host
```

Run the matching current comparison without source-root/revision, then repeat both with render-client. Do not mix those performance processes with other validation workloads.

Before claiming the complete mixed-workload requirement, extend AsteroidPerformanceWorkload with an explicit post-readiness phase clock and precomputed active/clear/disjoint targets: mine at 30 Hz using a cached tool, deplete selected fields together, move ships outside safety envelopes using the normal teleport API, wait for generation advances, cross to disjoint regions, then return and verify readmission. Stage the same documented short regeneration delay in both revisions without changing collision limits. Record phase markers, per-field queued/ready/generation events, native high water and readiness stalls. Capacity coverage must verify pressure-triggered retirement rather than assume maximum authored counts reach the configured ceiling. In-sample late join needs scheduling relative to the sample gate with N-1 initial observers; the existing launcher waits for the late peer before starting its measured sample.

The frozen final native comparison source SHA256 is `2a0fbaaa24bc898be41d75173cd53e6277ca53414b0d48f304b4d436b83be061`. Later changes in this turn are documentation, Python matrix/report tooling, and tests, not production runtime changes.


### Final ten-player comparison and handoff status

Ten-player pair: both 180.009 seconds / 10,800 samples. Frame p99 16.8014 ? 16.7986 ms; maximum 17.2118 ? 17.1451 ms. StepAsteroids p99 0.0350 ? 0.0333 ms; measured allocations zero in both. Native counts remain 7,500 bodies / 120,000 shape nodes through regeneration. Regeneration readiness 16.3327 ? 16.5326 seconds (+1.22%). No declared diagnostic threshold exceeded. Reports and source archives: `sMPGWM.Tests/TestResults/asteroid-lifecycle-baseline-10-final` and `sMPGWM.Tests/TestResults/asteroid-lifecycle-current-10-final`; comparison and exact hashes: `sMPGWM.Tests/TestResults/asteroid-lifecycle-native-comparison.json`. All four benchmark processes completed successfully and exited.

Core stages 8.1?8.5 are implemented with the architectural limits documented above. Regression validation and single-run 180-second native comparisons at both scales are complete. Full stage-8.6 acceptance remains open: repeat measurements, rendered host/client matrix, measured mixed crossing/mining/regeneration/join/capacity workloads, per-field waits, and full traffic/physics-step evidence. Do not mark the entire plan complete based on these component results. Next action is the workload extension and repeat/rendered matrix described above; no unfinished runtime code change or running tool process is left by this turn. All changes remain uncommitted for review.
