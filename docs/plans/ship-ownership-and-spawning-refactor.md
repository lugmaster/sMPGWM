# Ship ownership and spawning refactor plan

Status: Implemented and validated (2026-11-16).

Implementation notes:

- Ships own inventory and equipment; player and agent bindings share one exclusive owner slot. Factory assembly completes before world registration and announcement.
- Definitions are parsed directly into immutable canonical `ShipDefinition` instances through `GameplayCatalogueLoader`. `ShipData`, `ShipStats`, `ShipCatalogueLoader`, and `ShipState` are removed.
- Restoration installs both ship containers in one atomic item-store batch before restoring runtime, movement, and agent state and publishing the world. It does not apply starter resources. Replica resources remain authoritative-snapshot driven so local initialization cannot advance replication revisions.
- UI bindings now remain unbound until real ship containers are ready, without creating gameplay containers or placeholder views. See [Remove empty item views](remove-empty-item-views.md) for the follow-up implementation.
- Legacy `user://config/ships/Ships.yml` is explicitly rejected with instructions to move it to `ShipDefinitions.yml`. The gameplay compatibility protocol is now `7:ship-owned-containers`; saved state requires ship-owned inventory and rejects missing containers.
- Validation: `dotnet test sMPGWM.sln --no-restore` passed 644 tests, including the wrapper running 428 headless Godot cases. `python tools/validate_gameplay_data.py` validated 137 definitions and 40 rejection checks. Optional performance-matrix tests were not run.


Make each ship the unit of ownership, construction, and persistence. Player and hostile ships share the same inventory, equipment, runtime, and construction guarantees. Players and agents own ships; each ship references a validated, immutable definition from the gameplay catalogue.

Broader network synchronization unification is deferred. Replication changes in this plan are limited to the adaptations required by the new ownership model and definition types.

## 1 Establish one ownership model

```text
PlayerSession or HostileShipAgent
    └── ShipController
        ├── Inventory
        ├── Equipment
        └── Runtime
```

- Remove inventory creation, ownership, and disposal from `PlayerSession`.
- Expose one non-null `ShipController.Inventory` for both player and hostile ships.
- Keep `ShipLoadout` as an internal implementation detail if useful; equipment belongs to the ship.
- Make `HostileShipAgent` hold its controlled ship, matching the player relationship. Move agent lifetime management into the world.
- Use one owner binding that prevents simultaneous player and agent ownership. Keep binding and unbinding consistent in both directions.
- A player without a ship has no inventory or equipment. Changing ships changes the accessed containers; it does not implicitly transfer their contents.
- Tie inventory and equipment cleanup to the ship's lifetime, including failed construction and world teardown.

## 2 Use one final ShipDefinition

Replace the current mutable `ShipDefinition` deserialization model and validated `ShipData` runtime model with one final runtime definition. The parser constructs this definition directly from the parsed YAML input.

`GameplayCatalogues` exposes:

```csharp
public DefinitionSet<ShipDefinition> Ships { get; }
```

- `ShipDefinition` is the final, validated, immutable blueprint, shared by all ships using that definition.
- `ShipController` represents an individual ship. Its `Definition` property references the blueprint, while its runtime, inventory, and equipment hold instance state.
- Remove `ShipData` and the mutable deserialization model. No `ShipDefinitionDocument` is needed.
- Remove `ShipStats`, which duplicates a subset of definition values. Preserve its source values and the parser's numeric bounds and conversion checks in the final definition-loading path. Keep `ResolvedShipStats` as the effective gameplay stat value type.
- Remove `ShipCatalogueLoader`. Move its `Catalogue<ShipDefinition>` loading specification and source metadata into `GameplayCatalogueLoader`, using the existing shared catalogue pipeline. Keep ship-specific row parsing and validation in `ShipDefinitionParser`.
- Access completed ship definitions through `GameplayCatalogues.Ships`. `GameplayCatalogues` holds the published definitions; startup file loading remains in the loading pipeline. Update parser, validation, and test references to the relocated source metadata while preserving source-aware error reporting.
- Parse, resolve references, and validate during catalogue loading. Publish the completed catalogue only after validation succeeds.
- Publish one canonical instance per definition ID per loaded catalogue. Every ship using that ID references the same instance.
- Keep nested values and collections immutable, without exposing mutable backing arrays.
- Prevent runtime reassignment of a ship's definition.
- Rename `Ships.yml` to `ShipDefinitions.yml` and `ShipsSchema.yml` to `ShipSchema.yml`, matching the existing `ProjectileDefinitions.yml` and `ProjectileSchema.yml` convention.
- Update catalogue source paths, loading, consumers, and tests together. Account for the renamed files in user-data loading and compatibility handling.

```text
ShipDefinitions.yml
    → GameplayCatalogueLoader using the shared parsing and validation pipeline
    → GameplayCatalogues.Ships as DefinitionSet<ShipDefinition>
    → ShipFactory
    → ShipController
```

Spawning references the canonical definition from the catalogue and does not rebuild or revalidate it. “Exists once” means once per definition in the active catalogue; separate content loads and tests can have their own catalogues.

## 3 Make ShipFactory the construction boundary

Player and hostile creation use the same assembly path, parameterized by definition, initial loadout, ownership, faction, transform, and authority.

Before returning a ship, the factory initializes:

- Inventory and equipment using the world's item store.
- Runtime, initial equipment effects, resources, weapons, and movement configuration.
- Visuals and collision.
- Initial contents and owner binding.

Godot scene instantiation may briefly produce an uninitialized node, but that state stays private to construction. Do not register, simulate, or announce the ship until assembly succeeds. A successfully returned ship has valid inventory, equipment, and runtime references.

Construction failure releases all created resources and containers and rolls back any owner binding. No partially assembled ship or orphaned items become visible to the world.

Restoration and replication use the same structural guarantees, with restored or replicated contents instead of applying starter loadouts. Existing replication integration is adapted only as required to preserve these guarantees.

## 4 Introduce WorldSpawningController

Give `WorldSpawningController` responsibility for host-driven hostile spawning:

- Consume a `SpawningFixture` describing what spawns, where, and under which conditions.
- Let `DevelopmentSpawningFixture` supply the current alien fighter arrangement.
- Resolve spawn requests, enforce world capacity, create agents and ships through the common construction path, and publish successful spawns through the world.
- Track fixture progress centrally. Preserve the rule that restoring a world does not rerun fresh-session spawning.

Keep `GameWorld` responsible for entity registration and lifetime. Move the hardcoded alien loadout selection and hostile assembly out of `GameWorld.SpawnHostileShip` into the spawning and construction flow.

Spawning is authored and driven by the host. Clients receive authoritative spawn state and construct replicas through the existing replication flow. They do not evaluate fixtures or run hostile decision-making.

## 5 Migrate persistence replication and UI together

Restored player state currently contains inventory, while restored ship state contains equipment. Move both containers into ship state so persistence follows the same ownership model as runtime construction.

- Store inventory and equipment with ship state.
- Store player and agent ownership separately from container contents.
- Restore owner bindings and agent state alongside ships.
- Route item commands through the sender's authorized ship.
- Bind inventory UI and hotbar to the currently controlled ship; unbind when no ship is controlled.
- Audit the standalone containers created in `GameSessionFactory` so presentation does not create independent gameplay inventory.
- Adapt existing replication consumers and positional network schemas where required by the ownership migration. Payloads remain arrays and scalar values, with numeric indices for game-object references.
- Explicitly migrate or reject incompatible saved and session state.

## 6 Remove duplicate state and redundant checks

Remove `ShipState`, `ShipController.State`, and the controller's `CaptureState` copy operation. Position, rotation, and velocity remain on `ShipController`; update the HUD and other consumers to read those properties directly. Update existing spawning and movement tests to verify controller state without a duplicate mutable state object.

Keep `ShipController` and `ShipRuntime` separate: the controller owns Godot movement, collision, presentation, and scene lifecycle; its runtime owns gameplay stats, resources, effects, and rules. Keep `ShipRuntimeState` and `ShipMovementState` for explicit state capture and restoration.

Remove repeated inventory, loadout, and runtime configuration checks and static definition revalidation from ordinary gameplay paths once construction and catalogue publication guarantee those invariants.

Retain validation at boundaries for untrusted network input, restored state, authorization, and resource-loading failures. Retain checks for legitimate runtime conditions such as death, changed equipment, and a player without a controlled ship.

## Implementation order

1. Establish the final definition type, remove `ShipData`, `ShipStats`, and `ShipCatalogueLoader`, and update the shared loading pipeline, YAML filenames, consumers, and tests.
2. Establish complete assembly through `ShipFactory`.
3. Move containers to ships and unify player and agent owner bindings.
4. Migrate persistence, required replication integration, and UI bindings.
5. Introduce `WorldSpawningController` and adapt the fixtures.
6. Remove `ShipState` and its copy operations, then remove redundant checks once the new guarantees are established and verified.

## Acceptance tests

- Player and hostile ships leave the factory with the same construction guarantees, including inventory, equipment, runtime, and owner binding.
- Ships using the same definition ID share the canonical catalogue instance; published definitions and their nested data cannot be mutated.
- Invalid definitions fail during loading before the catalogue is published.
- Existing definition bounds and numeric conversion tests continue to pass after removing `ShipStats`.
- The shared catalogue pipeline loads ship definitions once per catalogue and preserves file and schema diagnostics after removing `ShipCatalogueLoader`.
- The HUD reads speed from controller velocity, and spawning, movement, and restoration remain correct after removing `ShipState`.
- Failed construction leaves no published ship, owner binding, orphaned items, or containers.
- Ship switching exposes the new ship's containers without implicitly moving contents. A player without a ship has no inventory or equipment binding.
- Ship destruction and world teardown release ship-owned containers and agent bindings correctly.
- Saving and restoration preserve both containers for player and hostile ships, including a non-empty hostile inventory, along with owner bindings and agent state.
- Existing late-join and item-command behavior remains valid after the ownership migration; stale or unauthorized commands remain rejected.
- Only the host executes spawning fixtures. Repeated fixture processing, player joins, and restored sessions do not duplicate fresh-session spawns.
- Inventory UI and hotbar bind and unbind correctly across ship assignment, switching, destruction, and restoration.

Any test-support code introduced in `sMPGWM.Game` follows the unique `TEST-SUPPORT` or `TEST-SUPPORT-CLASS` marker requirements in `AGENTS.md`. Preserve the 60 FPS simulation and 30 Hz network cadence without introducing unnecessary recurring allocations.
