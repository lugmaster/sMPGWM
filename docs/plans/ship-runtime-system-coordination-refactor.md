# Ship runtime and system coordination refactor plan

Status: Implemented; validation record below.

Make `ShipRuntime` the coordinator of a ship's gameplay systems. Each system owns its local state and mechanics; the runtime owns mechanics involving several systems and publishes their committed result. Equipment installation determines the capabilities available to the ship.

Use `ShipController` as the single synchronization boundary for the complete ship. It provides all outgoing ship state and receives all incoming ship updates, then delegates to the runtime and the appropriate state owners. Networking never bypasses it to synchronize individual ship systems.

Preserve the existing gameplay formulas, item ownership, host authority, 60 Hz simulation, and 30 Hz replication. Implement this as successive buildable changes with focused regression coverage.

## 1 Target architecture

### Capabilities come from installed equipment

| Installed equipment | Capability provided | Local configuration |
| --- | --- | --- |
| Engine or propulsion equipment | Movement and afterburner | Speed, acceleration, rotation, power demand |
| Shield generator | Shield protection and regeneration | Capacity, recharge time, downtime, power demand |
| Reactor | Energy generation | Production rate |
| Battery | Energy storage | Capacity and item identity |
| Weapon fixture | Weapon use and mounting capacity | Weighted capacity for mounted weapons |
| Weapon | A particular firing action within fixture capacity | Cadence, damage, supply, reload, presentation |
| Hull equipment | Armor contribution | Armor and mass |

Intrinsic health and mass remain part of the ship definition. All installed item mass and existing idle energy demand continue to contribute to the ship.

The installed `WeaponFixtureItemDefinition` provides weapon capability. `ShipDefinition.WeaponFixturePoints` supplies muzzle positions used when firing; those coordinates do not grant weapon capability. Preserve the existing light/medium/heavy weapon capacity costs and the atomic return of excess weapons to inventory when changing fixtures.

Distinguish three states explicitly: a capability exists, equipment is configured to perform an action, and the action is currently permitted. An installed engine remains a movement capability while power is depleted. An installed generator remains a shield capability while charge is zero or downtime is active. A fixture with no mounted weapons provides capacity but has no shot to execute.

Use one immutable configuration derived from the committed loadout, with capabilities and relevant item identities. Numerical modifiers cannot create hardware. A zero-valued stat does not prove that its equipment is absent.

### Ownership and dependencies

| Owner | State and mechanics | Coordination boundary |
| --- | --- | --- |
| `EquipmentController` | Containers, installed items, slot validation, fixture capacity, weapon groups, transfer preparation | Presents a proposed loadout to the runtime before committing it |
| `StatsController` | Numerical contributions, modifier order, effective values, source explanations | Resolves against the installed capabilities supplied by the runtime |
| Energy system | Stored energy, battery identity, production/demand balance, depletion, spending, capacity reconciliation | Receives aggregate demand; reports power availability |
| Shield system | Charge, regeneration/drain, absorption, downtime, capacity reconciliation | Receives power/life eligibility; returns unabsorbed damage |
| Movement system | Movement parameters, propulsion calculations, afterburner demand contribution | Receives input and operating permission; exposes configuration for prediction |
| Weapon system | Bindings, cadence, ammunition, reloads, local shot eligibility | Requests coordinated payment and shot admission from the runtime |
| Health system | Current health, capacity reconciliation, armor mitigation, health damage | Reports death to the runtime |
| Ability and effect systems | Grants, eligibility, behaviour instances, deadlines, modifier contributions | Report changes requiring stat/resource reconciliation |
| `ShipRuntime` | Cross-system operations, faction, conditions, revisions, gameplay publication | Coordinates equipment changes, power consequences, firing payment, damage, and death; prepares and installs gameplay state internally |
| `ShipController` | Complete ship integration, Godot body, transforms, collision movement, input, presentation, and ship synchronization | Sole capture/apply boundary for synchronization; delegates gameplay state to the runtime and other sections to their owners |
| `GameplaySimulation` | World-wide phase order, commands, AI, movement and combat scheduling | Calls ship coordination at the appropriate phase |
| Networking and codecs | Transport, encoding, peer/session checks, entity routing, recipient selection, delivery, and per-recipient baselines | Exchanges typed ship state exclusively through `ShipController` |

Use ordinary typed references and explicit calls. System objects can live for the ship's lifetime even when their capability is absent. Object existence is not gameplay capability. Mutating system APIs remain internal to the coordinated paths. UI consumes read-only views; networking obtains and applies ship state through `ShipController`.

Weapon ammunition, reload, and sequence state remain attached to the item, as they are today. Moving coordination into the runtime must not duplicate that state. The ship continues to own its inventory and equipment; this refactor changes gameplay responsibilities, not player/agent ownership.

```mermaid
flowchart TD
    N[Networking and codecs] <-->|Typed ship updates| SC[ShipController sync boundary]
    SC --> R[ShipRuntime gameplay coordinator]
    SC --> B[Movement and Godot body]
    SC --> E[Equipment and inventory]
    D[Ship and item definitions] --> E
    E -->|Prepared loadout| R
    R --> C[Installed capabilities]
    R --> S[Stats]
    R --> P[Energy]
    R --> H[Shields]
    R --> M[Movement]
    R --> W[Weapons]
    R --> L[Health]
    R --> A[Abilities and effects]
    R --> V[Committed gameplay views and revisions]
    V --> SC
    SC --> G[Presentation]
```

### One ship synchronization boundary

Choose `ShipController` because it already contains the complete ship: the physical body, inventory, equipment, weapons, and `ShipRuntime`. A runtime-level boundary would need to reach back into its owning controller to obtain or apply movement and container state. Keeping synchronization at the complete ship boundary preserves `ShipRuntime` as the gameplay coordinator.

Keep the capture/apply entry points together in `ShipController.Sync.cs`. Methods such as `CaptureSyncState` and `ApplySyncUpdate` operate on typed data. Internally they call the state owners' capture, validation, preparation, and installation operations. No networking caller directly uses `Runtime.Confirm`, writes a weapon's runtime state, walks equipment to construct packets, or restores the Godot body.

The boundary covers all synchronized ship data: movement and its configuration; capabilities and stats; health, shields, and energy; conditions, behaviours, and grants where replicated; inventory, equipment, and weapon groups; weapon ammunition/reload/sequence state; and ship-scoped accepted-action events. Player hotbars, session membership, world topology, entity-index assignment, and catalogue compatibility remain with their existing world/player/network owners.

One boundary can expose several typed update sections. Preserve the existing delivery and visibility requirements:

| Section | Synchronization requirement |
| --- | --- |
| Movement | Frequent samples with tick, movement configuration revision, and discontinuity metadata; local reconciliation differs from remote presentation |
| Capabilities, stats, conditions, and behaviours | Confirmed configuration/effect versions on which resource updates can depend |
| Resources | Small frequent updates validated against their required configuration/effect baseline |
| Inventory, equipment, groups, and weapon state | Container/item identities and revisions; retain which recipients currently receive each section |
| Accepted-action events | Event identity, timing, deduplication, and expiry; receiving a shot event does not execute damage or spend energy again |

Capture committed state into caller-owned or reused buffers. Capture is non-consuming: one recipient's send must not clear changes needed by another recipient or a late joiner. Keep per-recipient last-sent/acknowledged state in networking. Encode before reusing a buffer, and do not retain live mutable system arrays as an asynchronous packet snapshot.

On receive, networking checks the sender/session, decodes the positional payload, and resolves the target ship. The controller delegates semantic validation to the runtime and systems, checks section dependencies, and commits the applicable update before notifying observers. The controller must not reimplement shield, energy, or equipment formulas.

An update uses its own section revision and declared dependencies; do not gate every section on one global ship revision. Apply dependent sections together, or return a result identifying a missing baseline so synchronization can use bounded staging or request a fresh baseline. Stale and duplicate updates are harmless. Independent updates can continue when their own dependencies are satisfied. Full baseline application validates all included sections before changing any of them.

Preserve world-wide coordination: update remote collision bodies before replaying local prediction. Multi-container updates still use the shared item-store transaction, with affected ship controllers preparing their portions before commit. Neither case permits an alternate network entry into the systems. This preserves existing transaction machinery without adding ship-transfer gameplay policy.

Transport, RPCs, reliability channels, packet layout, scheduling, and recipients stay in networking. Client commands remain distinct from authoritative state application: the host accepts permitted action requests through the command path, not client-authored resource or equipment snapshots. Route ship-level command dispatch through the controller while retaining the existing world command scheduling and authority checks.

### One central physics loop and explicit simulation time

Keep `SynchronizationCoordinator._PhysicsProcess(double delta)` as the Godot entry point and `GameplaySimulation` as the owner of world phase order. During each phase, pass a shared `SimulationStep` value through `ShipController` to `ShipRuntime` and the relevant systems. Ships and systems do not register independent gameplay process callbacks.

`SimulationStep` is a readonly value carrying the absolute tick and fixed `DeltaSeconds`. One shared simulation timing definition supplies the 60 Hz rate, the `1.0 / 60` second interval, and duration-to-tick conversions. Retain the startup check requiring 60 physics steps per second. The fixed interval is simulation time; packet arrival delays and rendering frame durations do not change it.

Energy and shield rates use the supplied step duration. Movement uses that same duration for authoritative stepping, prediction, and historical replay. Shield downtime and other deadlines retain their absolute tick representation and existing rounding rules, using the shared timing conversion instead of `ShipRuntime.PhysicsStepsPerSecond` or scattered `60` literals.

The step value does not collapse world phases into a complete update of one ship at a time. Preserve configuration/resource, movement, shot-admission, and damage ordering across ships. Any prediction catch-up or replay executes individual fixed steps and does not advance authoritative resources.

Network publication remains every second completed physics step at 30 Hz. It captures state through `ShipController` without advancing the simulation again. `_Process(double delta)` remains for presentation and smoothing; its render delta is not passed into gameplay resource calculations.

## 2 Current code to change

Paths below are relative to `sMPGWM.Game/Scripts`.

| Current code | Refactor |
| --- | --- |
| `ShipSystem/ShipController.Sync.cs` (new) | Centralize every ship synchronization capture/apply entry point and delegate to the state owners |
| `NetworkSystem/SynchronizationCoordinator.cs`, `GamePlaySystem/GameplaySimulation.cs`, `MovementSystem/LocalMovementPrediction.cs` | Use the shared fixed-step timing contract through the ship boundary while retaining world phases and prediction-only replay |
| `ShipSystem/ShipRuntime.cs` | Delegate local resource mechanics; retain cross-system operations and lifecycle coordination |
| `EnergySystem/PowerSystem.cs` | Expand beyond energy arithmetic to own energy state, identity, spending, and power evaluation; use the consistent name `EnergySystem` |
| `ShieldSystem/ShieldSystem.cs` | Own charge, protection eligibility within the shield, absorption, recharge/drain, and downtime |
| `ShipSystem/ShipRuntime.Stats.cs` | Coordinate stat consequences by asking each affected system to reconcile its state |
| `ShipSystem/ShipController.Equipment.cs` | Move grant-source bookkeeping and gameplay change preparation into runtime coordination; retain construction and adapter wiring |
| `ShipSystem/ShipComponentCollection.cs`, `ShipComponentKind.cs` | Replace independently toggled presence with loadout-derived capabilities |
| `StatSystem/ResolvedShipStats.cs` | Separate numerical values from `HasEngine`, `HasShieldGenerator`, and other hardware flags |
| `StatSystem/EquipmentStatCalculator.cs` | Preserve calculation semantics while exposing equipment contributions and their sources |
| `MovementSystem/MovementCapability.cs` | Replace the one-expression component with explicit movement configuration and operating permission |
| `WeaponSystem/WeaponSimulation.cs` | Retain world queries and shot ordering; route cross-system shot admission through the runtime |
| `ShipSystem/ShipRuntime.Replication.cs`, `ShipRuntimeState.cs` | Make gameplay capture/validation/installation internal operations used by the ship boundary, without replaying gameplay |
| `NetworkSystem/NetworkManager.Gameplay.cs`, `NetworkManager.GameplayDeltas.cs`, gameplay codecs and receiver | Use controller capture/apply contracts; codecs consume typed state rather than inspecting the runtime |
| `NetworkSystem/NetworkManager.Items.cs`, `ItemSnapshotCodec.cs`, `NetworkManager.WeaponState.cs` | Move ship-state gathering and installation behind the controller; retain transport, recipient baselines, and wire validation |
| `MovementSystem/MovementStateAdapter.cs`, `MovementSnapshotApplication.cs` | Capture/apply ship movement through the same controller boundary while preserving remote-before-local ordering |
| `NetworkSystem/NetworkManager.Weapons.cs`, `NetworkManager.Reload.cs` | Route ship event delivery and command dispatch through the controller; retain transport and world scheduling |

Add a small health owner so damage coordination does not retain health arithmetic inside the runtime. Avoid creating a generic resource framework solely because health, shields, and energy each have a current amount; their mechanics differ.

## 3 Behaviour to preserve

Establish these as migration invariants before changing their implementation:

- Fresh authoritative ships initialize health and shields to capacity and energy to zero. Restoration and replica confirmation do not apply these starting values.
- An unchanged battery identity retains its energy, subject to capacity clamping. Replacing the battery clears stored energy.
- A charged battery can supply a production deficit without a reactor. A reactor can cover continuous demand without a battery. Per-shot energy costs retain their existing stored-energy requirement.
- Production equal to demand is sufficient under the existing power rule. Preserve the zero-demand case; do not introduce a new mandatory-reactor requirement through component construction.
- Depletion does not remove demand and create power oscillation. Held afterburner demand remains stable while depleted; removing propulsion clears the afterburner request.
- Shield depletion starts an absolute downtime deadline once. Preserve downtime across generator replacement and preserve the current distinction between depletion and capacity clamping.
- Unpowered shields drain according to the existing formula. Removing a generator clamps charge to zero; reinstalling equipment does not invoke fresh-ship initialization.
- Preserve modifier ordering, intermediate clamping, overflow checks, dormant modifiers for missing equipment, and health-capacity constraints.
- Damage uses shield absorption before armor and health. Death coordinates shutdown and current effect cleanup. All shots for a world step are admitted before damage is applied, preserving simultaneous lethal trades.
- Equipment preparation failures leave containers, grants, capabilities, resources, reload state, and revisions unchanged. Observers see the completed operation.
- Prediction replay does not spend energy, tick authoritative resources, fire weapons, or apply damage.
- Confirmed-state application installs the received state without replaying equipment installation, resource spending, damage, or accepted actions. Network section revisions and recipient visibility retain their existing meanings.

The intentional architectural change is removal of arbitrary component attachment as a parallel source of capability. Tests that detach a `Power` or `Shield` object while leaving hardware installed must be replaced with real equipment transitions. Ability admission and effect processing remain core facilities; their eligibility follows grants, conditions, and lifecycle rules rather than hardware attachment bits. Preserve behaviour expiry and grant ownership. A future silence or subsystem-disable mechanic should be designed explicitly if required.

## 4 Implementation sequence

### Phase 1 Establish regression coverage and contracts

Record a baseline for resource outcomes, movement revisions, equipment transactions, restoration, and gameplay publication. Extend existing tests only where they lack the agreed capability distinctions or failure cases.

Specify the small contracts required by the coordinator: proposed equipment configuration, system configuration inputs, power result, damage remainder, and prepared shot admission. Define the shared `SimulationStep` and timing conversions, plus the controller's typed sync capture/apply contract, section revisions, baseline dependencies, and apply outcomes. Use value types or reused buffers for recurring operations. State clearly which methods prepare, commit, or publish.

Acceptance: representative engine, reactor, battery, generator, fixture, and weapon transitions have expected outcomes. Existing formulas and tick ordering have a baseline against which each extraction can be compared.

### Phase 2 Give systems ownership of their mechanics

Move `_energy`, `_batteryIdentity`, depletion calculation, charging, spending, and energy clamping into the energy system. Move `_shield`, shield downtime, `ChangeShield`, absorption, and regeneration/drain into the shield system. Move health state and armor/health calculations into the health system.

Keep runtime resource properties as read-only facades during migration. `AdvanceResources`, `TrySpendEnergy`, `ResolveDamage`, and `InitializeResources` delegate to system operations while preserving their gameplay outcomes. Migrate timed operations to the shared `SimulationStep`, supplied through `ShipController`; remove dependence on `ShipRuntime.PhysicsStepsPerSecond` and local timestep literals. Temporary signature adapters delegate to the same timing definition and are removed after their callers migrate.

Local operations return results without publishing ship events. `ShipRuntime` evaluates consequences for other systems before publication. Capture and confirmation delegate to the new state owners immediately, so the old runtime fields are removed rather than mirrored.

Acceptance: resource and combat regressions pass with state stored once. Energy and shield mechanics can be exercised without constructing a Godot ship or inspecting other systems.

### Phase 3 Make equipment changes one coordinated operation

Move gameplay preparation from `ShipController.Equipment` into `ShipRuntime`. Retain `EquipmentController` and the item store's existing transaction boundary. Prepare capability configuration, numerical inputs, source grants, battery consequences, and weapon bindings from the same proposed loadout.

The operation follows this order:

1. Validate item placement and fixture capacity, including any weapons returning to inventory.
2. Prepare capability, stat, grant, and system changes; validate bounds and revision increments before mutation.
3. Commit containers and all prepared gameplay changes within the existing item transaction, with no remaining validation or fallible preparation in the install step.
4. Reconcile resources and operating permissions; cancel invalid reloads and update movement configuration.
5. Publish the committed equipment and gameplay views after internal coordination is complete.

Build capabilities from the existing typed item definitions. Retain the current YAML authoring format; adding a different engine or generator continues to use those definitions. Keep the compiler from item definitions to runtime contributions in one place.

Remove `StageComponentChange` as a production capability mutation API and migrate its tests and process fixtures in this phase. Transitional `Has*` or legacy component fields may remain as read-only projections for existing adapters, but cannot retain independent mutable state. Update affected serializer validation alongside the change so every intermediate commit remains runnable.

Acceptance: installing and removing hardware controls capability without a second attachment operation. Fixture removal still returns weapons atomically. Failed swaps change nothing and successful swaps expose no partial state.

### Phase 4 Separate capabilities from numerical stats

Make `ResolvedShipStats` numerical. Supply installed capabilities separately to stat resolution and configuration validation, preserving the current rule that modifiers cannot activate a missing subsystem.

Keep the distinction between intrinsic ship values, equipment baseline contributions, ship-definition modifiers, and active modifier sources. Expose item identity in stat explanations so a value can be traced back to installed equipment. Remove the current split where numerical equipment provenance disappears into a baseline while grants retain their source.

Preserve exact calculation stages during this change. Flattening every equipment and ship value into an ordinary flat modifier would change existing intermediate clamping, especially with negative ship modifiers. Extend contribution representation as needed to preserve those stages; compare edge cases against the baseline. Reconstruct equipment contributions once during restore and do not also reapply them from saved modifier sources.

Recompute installed contributions on configuration changes and effective values on modifier changes. Use cached immutable item data, arrays, and bounded storage rather than scanning equipment or allocating explanation objects each tick.

Acceptance: existing numerical results remain stable, missing equipment stays unavailable, and source explanations distinguish ship, item, and behaviour contributions. Legacy serialized flags are generated by the adapter from capabilities until the final schema change.

### Phase 5 Consolidate cross-system mechanics in ShipRuntime

Keep these operations explicit and readable:

| Runtime operation | Coordination |
| --- | --- |
| Equipment or modifier change | Resolve stats, configure systems, reconcile resources, reevaluate permissions, update revisions |
| Afterburner request and resource advance | Obtain propulsion demand, evaluate energy, then apply power consequences to movement, shields, and weapons |
| Shot admission | Validate fixture/weapon readiness, prepare energy or ammunition payment, and commit payment and weapon cadence together |
| Damage | Ask shields to absorb, pass remaining damage to health, then coordinate death consequences |
| Death | Stop actions, clear afterburner, cancel reloads, expire existing death-cleared effects, and request body/input shutdown |

Use the same reconciliation path after equipment changes, modifier edits, behaviour application, and behaviour expiry. Avoid hidden gameplay writes in `Changed` subscribers. Move reload cancellation out of `ShipController.OnRuntimeChanged`; its body/input/presentation reactions remain adapter work.

Weapon simulation retains hit queries, muzzle transforms, shot ordering, and the world-wide damage phase. The runtime owns the coordinated payment/admission boundary, not raycasting or every ship's simulation. Rejected admissions cannot consume resources or advance accepted-shot sequence; preserve existing cadence semantics for ineligible attempts.

Keep `GameplaySimulation` as the sole world scheduler. Preserve its existing phase order: transfers; configuration and expiry; ability commands; afterburner/resource coordination; agent decisions; reload maintenance; movement; shot admission; damage and result publication. This refactor does not move an individual ship's damage ahead of other ships' shot admission.

Publish after each committed gameplay operation. Do not redefine all revisions as one increment per tick: gameplay deltas and movement history rely on meaningful changes within a step. Remove redundant movement refreshes only after proving the new coordinator updates every relevant path.

Acceptance: local systems implement their own formulas, the runtime contains the cross-system decisions, and `ShipController` no longer decides gameplay power or reload policy.

### Phase 6 Centralize ship synchronization and remove the old model

Implement the sole synchronization boundary in `ShipController.Sync.cs`. Route gameplay snapshots/deltas, item and equipment confirmation, weapon state, movement samples, and ship events through it. Capture methods gather from the existing owners; apply methods delegate preparation and commit to them. Migrate ship command dispatch to the same facade while keeping requests separate from confirmed state. Remove each former external path as its replacement lands.

Introduce a movement-specific configuration value carrying numerical movement parameters, installed propulsion, and operating permission. Preserve the revision that associates a configuration with prediction history. `ShipController` remains responsible for Godot collision movement; prediction uses the same movement calculations and historical configuration. Loss of propulsion preserves existing drift, while death preserves the existing body shutdown.

The controller gathers state through system snapshots. Saved-state restoration can use a distinct contract from live sync, but shares the underlying preparation and installation rules. Prepare equipment and its derived configuration first, validate all saved system states and their cross-system consistency, then install and publish together. Restore deadlines, weapon item state, grants, and revisions without simulating or refilling resources.

Clients apply authoritative configuration and resources through the controller coherently. Remote ships must work from replicated capability/configuration data even when their equipment inventory is not available locally. Neither a partial equipment replica nor a late movement sample may overwrite a newer authoritative configuration. Keep structural payload validation in codecs and reusable semantic validation with the owning systems/runtime; avoid duplicating shield and power formulas across validators. Keep synchronization buffers and baseline bookkeeping outside gameplay state, and retain independent movement/resource/item update versions.

Update `GameplaySnapshotCodec`, snapshot buffers/entries, delta state/receiver, movement serialization/history, world restoration, HUD consumers, and ability eligibility together. Keep payloads positional arrays and scalar values, with numeric entity references. Update field counts, masks, epoch dependencies, and the gameplay compatibility fingerprint; the current fingerprint is `8:unified-ship-stats`.

Default compatibility policy for this refactor: reject incompatible network/configuration versions and old restore-state shapes before installing state. Do not silently interpret old component masks as the new capability representation. Keep existing gameplay definition files compatible. Add a saved-state conversion only if retaining older saved states becomes an explicit requirement.

Remove `ShipComponentCollection`, the old attachment enum/API, legacy `Has*` projections, transitional wrappers, and obsolete test constructors once all consumers have migrated. Keep one file per new class, enum, or record and maintain Godot `.uid` metadata when moving or removing scripts.

Acceptance: host, replica, prediction, save/restore, and UI all use the same meaning of capability and operating state, with no writable duplicate representation. Every network capture/apply path for a ship goes through `ShipController`; no parallel runtime, equipment, weapon, or body synchronization entry remains. The existing channel scheduling and recipient visibility remain intact.

## 5 Validation gates

Run focused tests with each phase, then the complete suite after integration. Update existing cases to the new APIs; add tests for behavioural boundaries rather than mirroring implementation details.

| Area | Required coverage |
| --- | --- |
| Equipment and capabilities | Bare ship; each installation/removal; fixture with no weapons; weighted capacity; failed swap rollback; grant/source cleanup |
| Energy and shields | Reactor-only supply, battery-only supply, exact demand, exact shot cost, held afterburner depletion, generator removal, downtime and identity rules |
| Stats | Modifier order, negative values and clamping, invalid/overflow values, dormant sources, no double contributions after restoration |
| Coordination | Shot/payment atomicity, resource changes during firing, same-step power consequences, shield overflow damage, death shutdown, simultaneous lethal trades |
| Movement | Equipment and power changes across prediction history, stale configuration rejection, no gameplay side effects during replay, drift and death behavior |
| Simulation time | Equal resource/movement outcomes after 60 fixed steps regardless of rendering cadence; unchanged deadline rounding; duplicate ticks do not advance resources; prediction replay and 30 Hz publication do not tick resources again |
| Networking and restoration | Full snapshots and resource deltas, malformed state rollback, reordered delivery, late join without local equipment details, partially charged batteries, shield downtime, reload restoration |
| Central sync boundary | Every ship section round-trips through the controller; duplicates do not replay actions; missing dependencies do not partially apply; section revisions remain independent; capture serves multiple recipients without consuming changes; recipient visibility is preserved |
| Performance | Existing warmed allocation limits for stats/resources/publication, five and ten ships, stable 60 Hz simulation and 30 Hz publication under the existing workload |

Use the existing `EquipmentResourceTests`, `AfterburnerResourceTests`, `RuntimeStatModifierTests`, `EquipmentSystem/WeaponCapacityTests`, weapon/health tests, movement synchronization/history tests, gameplay delta/publication tests, and world restoration tests as the starting coverage. Replace `ShipComponentLifecycleTests` with equipment-driven lifecycle coverage while retaining useful rejection, idempotence, expiry, and disposal assertions.

Update `tools/fixtures/EquipmentAbilityVerification.cs.txt` and its process assertions: its current attachment cycles and late-join scenario directly call `StageComponentChange`. Exercise real equipment transitions after migration. Any new test-support code in `sMPGWM.Game` requires the unique markers and consuming test names specified in `AGENTS.md`.

Integration commands after implementation:

```powershell
dotnet test sMPGWM.sln --no-restore --verbosity minimal
python tools/validate_gameplay_data.py
python tools/run_shield_slice.py --players 10 --impaired --variants
git diff --check
```

The normal test command includes the wrapper for in-engine Godot tests. Run the existing five/ten-player performance scenarios separately and compare resource, simulation, and publication costs against the baseline. Record ENet harness results separately from a live GodotSteam MultiplayerPeer check; Steam initialization alone is not transport validation.

## 6 Completion criteria and scope

- Equipment determines installed capabilities, including weapon use through the fixture.
- Each system owns its local mechanics and state; `ShipRuntime` owns interactions and consistent publication.
- `ShipController` is the only ship synchronization boundary. It provides all ship sync data and receives all ship sync updates, delegating internally without duplicating gameplay rules. Networking owns encoding and delivery.
- One central physics loop passes the tick and fixed duration through the ship coordinator chain. Systems share the timing definition, presentation uses render delta, and network publication does not advance gameplay.
- A caller can trace an equipment change through capability, stats, resource consequences, and replication without following gameplay event callbacks through the Godot controller.
- There is one authoritative representation of each resource, item state, and installed configuration, with explicitly versioned views for prediction and replication.
- Existing gameplay outcomes and measured allocation budgets pass the migration gates, except tests deliberately replaced because arbitrary component attachment is removed.
- Definitions remain suitable for shared player/agent ships and modded equipment using the supported mechanics.

Respawn, ship transfer policy, a generic ECS, and a new visual editor remain outside this refactor. Networking changes centralize access to ship state and adapt schemas; they preserve transport and delivery responsibilities. Preserve the existing death behavior while moving its coordination; the separate [ship lifecycle discussion](../refine/ship-lifecycle-death-and-respawn.md) retains its unresolved gameplay decisions.


## Implementation record (2026-11-18)

- Replaced arbitrary component attachment with immutable installed equipment configuration and numerical-only stats. Equipment explanations retain item identities without reapplying their numerical contributions.
- Extracted energy, shield, and health state/mechanics into their owners. Runtime coordinates equipment preparation, stat consequences, shot payment/admission, power, reload cancellation, damage, and death. Confirmed-state installation does not execute gameplay.
- Added shared fixed simulation timing and movement configuration with installed propulsion and operating permission. World phase order and prediction-only replay remain intact.
- Routed ship synchronization, restoration, movement, accepted events, and command dispatch through the controller. Gameplay compatibility is now `9:installed-ship-configuration`; resource and weapon updates report missing dependencies separately from invalid/stale updates.
- Replaced component-attachment tests and process fixture actions with equipment transitions; added ownership, publication atomicity, reload-overflow rollback, capability, source provenance, and synchronization boundary regressions.

Validation: `dotnet test sMPGWM.sln --no-restore --verbosity minimal` passed 687 tests, including the in-engine wrapper. Gameplay-data validation passed 137 definitions and 40 invalid-input checks. `git diff --check` passed. The pre-existing `UiIcon.Size` hiding warning remains.

Five/ten-player Release combat smoke runs used nine weapons at 60 configured shots/second for 90 seconds, one repeat. All peers exited successfully; publication averaged 30.000/29.983 Hz and host step p99 was 0.977/2.415 ms. The ten-player run overlapped a test run and had a 55.892 ms maximum step and 114 pending-shot presentation drops, so these are smoke measurements, not proof of a regression-free full performance matrix. Raw runs are retained locally under `docs/measurements/ship-runtime-refactor-20261118-smoke` (ignored generated artifacts).

The initial shield process harness and an unchanged HEAD baseline failed because development enemy spawns killed ships during the non-combat ability scenario. The harness now disables those spawns only in its staged project and accepts an evidence prefix to preserve historical reports. ENet harness results are recorded separately from Steam; no live multi-peer GodotSteam transport validation was performed.

Final process gate: `python tools/run_shield_slice.py --players 10 --impaired --variants --evidence-prefix runtime-refactor-` passed with all ten processes exiting zero, 6,640 observations and 3,484 entity revisions. Evidence: [ten-player impaired ENet run](evidence/runtime-refactor-cleanup-equipment-resources-variants-enet-10-impaired.txt). The fixture preserves ship-owned inventory during control swaps and cycles engine/hull/reactor/battery/fixture hardware independently of the generator-removal expiry scenario.

Performance comparison: [local smoke report](../measurements/ship-runtime-refactor-20261118-smoke/comparison.md). Historical five/ten-player combat p99 was 0.981/2.102 ms versus 0.977/2.415 ms in this smoke; allocation was 0.213/0.516 MB/s versus 0.215/0.474 MB/s. The full multi-repeat performance matrix and live GodotSteam multi-peer transport remain unvalidated.
