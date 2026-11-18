# Remove empty item views

Status: Implemented and validated (2026-11-16).

Implemented `ItemHotbarController` unbinding, real-container readiness gating in local presentation, and explicit hotbar presentation cleanup. Removed `EmptyItemViews`. Hotbar assignments survive lifecycle rebinding; dead ships retain their owner and containers while ability availability follows their live state. Inventory transfer and respawn remain deferred.

Validation: `dotnet test sMPGWM.sln --no-restore` passed 644 tests, including the integration wrapper running 434 headless Godot cases. Focused headless validation and `git diff --check` also passed. Optional performance matrices were not run.

Remove `EmptyItemViews` and bind inventory, equipment, and hotbar presentation to the controlled ship's actual containers. Do not introduce replacement placeholder views or gameplay containers for UI startup.

## Current gameplay assumptions

- A player in normal gameplay has a ship. Ship hopping changes the controlled ship and the containers shown by the UI; it does not transfer inventory contents.
- Ships can enter the existing `dead` state, but there is no player death and respawn flow. The dead ship remains present with its inventory, equipment, and player binding intact.
- Consequently, this work requires no inventory transfer, temporary container, replacement ship, or respawn handling.
- Session startup, shutdown, and transient replication rebinding still require safe presentation lifecycle handling. These are not new shipless gameplay modes.

## Implementation

1. Give `ItemHotbarController` a genuine unbound lifecycle state, without fabricated inventory or equipment snapshots. Retain hotbar assignments while unbound, unsubscribe from previous containers, revoke editing, invalidate cached availability, and reject item-dependent actions until real containers are bound.
2. Update `GameSessionFactory` to construct session services without `EmptyItemViews`. Keep inventory and hotbar presentation unbound until the local ship and its authoritative item baseline are ready. Preserve restored hotbar assignments and initialize starter assignments only after binding real equipment.
3. Update `LocalPlayerBindings` to bind the inventory panel, transfer service, hotbar, and targeting to the current ship. On ship changes, revoke stale edit sessions, cancel targeting, remove old subscriptions, and bind the new ship without moving items. During startup, teardown, or incomplete replication binding, unbind presentation instead of supplying empty views.
4. Ensure `UiCanvas` can unbind hotbar presentation cleanly, including subscriptions and interaction state. Unbinding must not erase saved hotbar assignments or dispose ship-owned containers.
5. Delete `EmptyItemViews` and all references. Remove obsolete fallback branches and constructor dependencies. Keep lifecycle checks needed for asynchronous startup and shutdown; do not broadly change ownership, topology, or network schemas.

## Acceptance checks

- No `EmptyItemViews`, substitute placeholder views, or UI-owned inventory/equipment containers remain.
- Startup before initial spawn or item-baseline arrival does not expose stale items or permit inventory/hotbar item actions.
- Once ready, the UI reads the controlled ship's real inventory and equipment.
- Ship hopping changes the displayed containers without moving, copying, deleting, or duplicating items. Previous-container changes no longer update the local UI.
- Hotbar assignments survive rebinding and are reevaluated against the new ship; stale edit sessions and targeting are cancelled.
- Entering the existing dead-ship state keeps the ship, owner binding, inventory, and equipment. Existing action restrictions remain in effect.
- Restoration binds the saved ship containers and preserves saved hotbar assignments without applying starter defaults again.
- Disconnect, initialization failure, repeated unbinding, and session shutdown release subscriptions safely.
- Run the relevant binding, hotbar, session-startup, restoration, and headless Godot tests, followed by the full solution test suite.

## Deferred to respawn implementation

Inventory preservation on player death, a temporary inventory container, replacement-ship construction, transfer and rollback rules, equipment retention, respawn timing, and associated persistence/network changes belong to a separate future respawn plan. The requested temporary-container approach remains a future requirement; do not implement it as part of removing empty views.

Any new test-support code in `sMPGWM.Game` must follow the unique marker and consuming-test requirements in `AGENTS.md`.
