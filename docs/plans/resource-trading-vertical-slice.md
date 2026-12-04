# Resource trading vertical slice

Status: implemented; automated and two-process ENet checks passed. Steam and larger-session acceptance remain unverified.

## Implementation verification (2026-12-04)

Implemented authored starting currency and resource prices, station loadouts and pricing policy, world-owned accounts and traders, explicit system sizes, prepared exact-quantity transactions with rollback, simulation replenishment, reliable trading requests and aggregate confirmations, reconnect credentials, boarding controls, and the independent wallet HUD.

- `python tools/run_tests.py`: passed all three groups (70, 56, and 1194 tests); the nested Godot run passed 877 cases.
- Transaction coverage includes rollback at each install stage, publication failures, exact stack operations through 4096 slots, overflow and rejection cases, competing buyers, and replenishment.
- Protocol coverage includes host queued purchases/sales, request replay and changed duplicates, liftoff before execution, and malformed/stale aggregate state with no partial installation.
- Account coverage includes zero-balance reconnect, distinct identities, conflicting live bindings, ship destruction, and world-scoped credential invalidation.
- Grid interaction coverage includes exact Ctrl+left-click trades, cross-inventory native drag/drop, click pickup/drop, vendor rearrangement rejection, player-side visual arrangement, search/tab filtering, stale-carry cancellation, pending guards, and unbinding. A graphical input test drives real mouse press/motion/release through Godot for purchases and sales.
- Inspected the rendered boarding menu and wallet HUD at 1920x1080. Capture: `sMPGWM.Tests/TestResults/trading-grid-ui/boarding.png`.
- `python tools/run_trading_transport.py`: passed a separate-process ENet host/client journey through grant, docking, remote buy/sell, last-item competition, replenishment, and same-process reconnect with a changed peer ID and retained account/balance. Report: `sMPGWM.Tests/TestResults/trading-transport/20261204-220531-715635/summary.json`. The fixture arranges docking positions and advances the replenishment deadline explicitly; it uses production population, transactions, RPCs, and readiness. The competing sends are not guaranteed to use the same revision; deterministic same-revision conflict coverage is provided by the transaction tests. Headless runs emit existing DisplayServer key-label warnings.
- Steam transport acceptance, five-player trading cadence smoke test, and ten-player trading admission scenario remain unverified. Host-only and replica tests are not evidence for those transport scenarios.

Protocol/data identities advance directly: gameplay protocol 25, universe manifest 5, item catalogues 4.0.0, player loadouts 2.0.0. Persistence remains out of scope.


## Playable outcome

Two players enter a fresh generated world, receive their loadout currency, dock at a trading station, and buy and sell resources offered by that station's system. The host commits items, stock, and currency together. Both players see authoritative results, including when they compete for the last available item. Station stock replenishes during the running game.

This is one vertical slice. Data, simulation, transactions, networking, and UI are implementation responsibilities inside the same delivery. An isolated wallet, stock generator, or trading screen does not complete it.

Every game start may create a fresh world. Persistence is prepared elsewhere and is explicitly out of scope: no disk save/load, save UI, migration, transaction journal, or save/reload acceptance requirement. Keep runtime ownership suitable for future persistence without implementing it here.

## Scope and gameplay rules

| Concern | Rule for this slice |
| --- | --- |
| Currency | One currency, represented by nonnegative `long` whole units. No fractional balances or currency inventory items. |
| Ownership | A world-owned player account owns currency. A live `PlayerSession` references it; a ship does not own it. |
| Starting grant | `StartingCurrency` comes from the selected player loadout and is applied once when that player's account is created in the running world. Zero balance still means an existing account. |
| Lifetime | Ship replacement, death, respawn, and reconnect to the same running world do not regrant currency. Ending the world discards its accounts. |
| Authority | The host validates and executes every balance mutation and trade. Client balance and stock views are read-only. |
| Trade access | The player must control a living ship docked at the target, non-destroyed trading station. Revalidate at execution time. |
| Catalogue | The unique union of resource definitions offered by all planets and moons in the station's system. Stars and other systems do not contribute. |
| Buying and selling | Players buy resources from the catalogue and sell only those same resource definitions from their controlled ship's cargo. A sold-out catalogue entry remains eligible for sale. |
| Stock | Each station has its own quantity per catalogue resource. Stations in the same system share the catalogue, not stock or money. |
| Quantity | An explicitly chosen positive quantity is fulfilled completely or rejected. No silent partial purchases or sales. |
| Prices | Authored resource base values and a shared buy/sell policy. Prices do not vary with station tier, supply, or demand in this slice. |
| Inventory | Purchases respect existing stack limits, merging, inventory growth, and maximum capacity. Money remains accessible independently of cargo. |

Proposed gameplay defaults for implementation, adjustable through data:

- Start each trader at its configured stock capacity for every catalogue resource.
- Refill stock to capacity at each replenishment interval. Sales increase stock up to that capacity; reject sales exceeding the remaining room.
- Trader currency changes through trades only; it does not replenish automatically.
- Replenishment uses host simulation time, continues for unloaded but living stations, and stops for destroyed stations. No wall-clock/offline catch-up is needed.
- Replenishment occurs before queued trade commands in the selected simulation step. Affected stale quotes are rejected and refreshed, never silently repriced or resized.
- Continue the existing disconnect policy for ships and cargo. Preserving disconnected ships or purchased cargo across reconnects is outside this slice; retain the player's currency account while the world runs.

## Existing implementation and integration points

Paths below are relative to the repository root.

| Existing code | Finding and planned use |
| --- | --- |
| `Scripts/WorldSystem/PlayerSession.cs` | Connection/control state is keyed by peer ID. Add an account reference; do not make peer ID the persistent owner of a running-world balance. |
| `Scripts/WorldSystem/GameWorld.cs` and player spawn paths | Own the account registry and perform first-time enrollment before player readiness. Disconnect removes connection state but retains the account. |
| `Scripts/LoadoutSystem/ILoadout.cs`, `LoadoutDefinition.cs`, `DefinitionLoadout.cs` | Extend the loadout contract with starting currency. Account initialization is separate from `Equip`, which may run for ship construction. |
| `Scripts/WorldSystem/GameWorld.SpaceStations.cs` | `GenerateSpaceStations()` already places stations in generated worlds. Initialize traders here through a shared population service. |
| `Scripts/UniverseSystem/UniverseGenerator.cs` | Generation knows each system's size index, but `UniverseSystemDefinition` currently retains only ID, sun ID, position, and radius. Preserve the size explicitly. |
| `Scripts/UniverseSystem/CelestialResourceCatalogue.cs` | Resolve actual planet/moon game types to resources using the manifest's resource catalogue. This does not depend on visual residency. |
| `Scripts/ItemSystem/ItemStore.cs` | Private preparation and deferred publication exist, but public item mutations commit and publish immediately. Trading needs an exact-quantity prepared operation and an aggregate transaction boundary. |
| `Scripts/EquipmentSystem/InventoryEquipmentTransferService.cs` | This is an inventory/equipment UI adapter. Keep currency and trading orchestration out of it. |
| `Scripts/NetworkSystem/NetworkManager.Stations.cs` | Reuse the reliable command, sender validation, control-generation, and request-history patterns. |
| `Scripts/NetworkSystem/NetworkManager.Items.cs` and `Scripts/GamePlaySystem/GameplaySimulation.cs` | Queue trade mutations into the host simulation and coordinate item confirmation with trade results. |
| `Scripts/UiSystem/OverlayMenuSystem/StationBoardingMenu.cs` | Currently renders an empty station inventory beside ship cargo. Turn this into the resource-trading interface. |
| `Scripts/UiSystem/UiCanvas.Stations.cs` | Bind the trader view when boarding; release subscriptions and invalidate trading access on departure or control changes. |
| `Scripts/UiSystem/HudSystem/PlayerStatsPanel.cs` | Currently reads ship statistics through `ControlledShip`. Add currency from the local account independently of that ship reference. |

The `Scripts/` paths in this table are under `sMPGWM.Game/`. Existing in-memory world capture/restoration is context for future persistence, not a save/load deliverable for this slice.

## Authored data

### Player loadouts

Add required `StartingCurrency` to `assets/game_data/loadouts/loadouts.yml` and its schema. Update the loadout parser, validation, implementations, callers, and tests directly. Agent loadouts can explicitly use zero; equipping an agent never creates a player account.

Initial tuning proposal: starter `1000`, development `10000`, alien fighter `0`. These values are gameplay tuning, not constants in account creation.

### Station loadouts

Add `assets/game_data/loadouts/station_loadout.yml` and `station_loadout.schema.yml`, loaded through the existing catalogue infrastructure.

```yaml
Version: "1.0.0"
StationLoadouts:
  - Id: basic
    StockCapacityPerItem: 100
    ReplenishmentIntervalSeconds: 300
    StartingCurrency: 5000
  - Id: advanced
    StockCapacityPerItem: 250
    ReplenishmentIntervalSeconds: 180
    StartingCurrency: 15000
  - Id: superior
    StockCapacityPerItem: 500
    ReplenishmentIntervalSeconds: 120
    StartingCurrency: 50000
```

These are initial tuning values. `StockCapacityPerItem` is total trader supply for each resource, not the item's inventory `StackLimit`; a purchase may fill multiple cargo stacks.

Use the existing universe terminology: `small -> basic`, `medium -> advanced`, `large -> superior`. `large` corresponds to the requested big system. Use `superior` consistently as the loadout ID.

Reject duplicate/missing required loadouts, unknown fields, nonpositive capacities/intervals, invalid currency, and values that cannot safely convert to simulation ticks. Include these catalogues in startup validation and gameplay compatibility checksums.

### Resource pricing

Add required positive integer `BaseValue` to resource definitions in `assets/game_data/items/resources.yml`, their runtime definition/parser, category schema, and the aggregate authoring schema. Author a value for every resource, including those absent from a particular generated world. Do not infer price from mass or combat statistics and do not silently supply missing prices.

Add a small shared pricing-policy definition and schema through the same loading infrastructure, for example `assets/game_data/trading_policy.yml`:

```yaml
Version: "1.0.0"
TraderSellBasisPoints: 10000
TraderBuyBasisPoints: 7000
```

Names are from the trader's perspective: the player pays the trader's sell price and receives its buy price. Validate `0 < TraderBuyBasisPoints <= TraderSellBasisPoints <= 10000` for this slice.

Calculate each unit quote first, then multiply by quantity with checked integer arithmetic:

- Player purchase unit price: `ceil(BaseValue * TraderSellBasisPoints / 10000)`.
- Player sale unit price: `max(1, floor(BaseValue * TraderBuyBasisPoints / 10000))`.
- Reject overflow before mutation; enforce bounds on base values and all intermediate arithmetic.

For example, `BaseValue: 20` produces a purchase price of 20 and a sale price of 14. Reject any policy/definition combination whose resulting sale price exceeds its purchase price. Per-unit rounding makes splitting a quantity into requests economically equivalent.

Quality, modifiers, equipment pricing, and dynamic markets are deferred. Put valuation behind a focused resource-pricing function/service; future equipment valuation can evaluate actual instances without changing the trade commit contract. Do not implement unused quality or modifier abstractions now.

## Runtime ownership and population

- Introduce a focused `EconomySystem` for accounts, currency transfers, pricing, trader state, and trade orchestration, with one primary type per file.
- Keep accounts in the running `GameWorld`, keyed by verified player identity and assigned a numeric runtime account reference. `PlayerSession` references the account. Account existence is the starting-grant marker.
- Expose Steam's already verified peer-to-Steam-ID association through the transport boundary. Derive the host's account from its authenticated local Steam identity as well. Never recover an account from a client-supplied display name or arbitrary identity string.
- For LAN reconnects, use a host-issued world-scoped reconnect credential retained in client process memory above disposable connection/session objects, with a host-side verifier. Scope it by an identity for the running world, not just the host address or universe seed. Losing that credential does not authorize claiming another account. No credential persistence is introduced. Test identities use explicitly marked test setup.
- Prevent two live sessions from controlling the same account. Discard credentials, accounts, request histories, and balances when the world ends. Offline accounts do not count against the ten active-player limit.
- Add an explicit system-size enum/value to `UniverseSystemDefinition` and populate it from the generator's chosen size. Update manifest encoding, validation, identity/version inputs, constructors, and fixtures directly. Do not infer size from orbital radius or overall universe size.
- Resolve a station's system through `SpaceStationInstance.PlanetId -> UniverseBody.SystemId`. Build a deterministic, deduplicated resource catalogue from all that system's planets and moons. Use stable catalogue ordering and numeric definition indices at runtime/on the wire.
- Keep trader state world-owned by stable station ID, separate from pooled physical station nodes. Store loadout reference, ordered catalogue, stock array, currency account, revision, and next replenishment tick.
- Resource stock is an array of quantities, not a second set of item entities. Buying materializes resource items in cargo; selling consumes them into stock. The trading UI must not invent item entity identities for catalogue cells.
- Keep catalogue membership even when quantity is zero. Empty catalogues are valid and show an explicit no-resources state; unresolved or non-resource references are definition errors.
- Share immutable system catalogues where useful, but allocate independent mutable stock and balances per station.
- Fixtures and production generation call the same trader population service. Fixture data may simplify the world, but must not supply a separate implementation of pricing, account creation, or stock rules.
- Schedule replenishment using simulation deadlines. Do not scan celestial resources, rebuild catalogues, or allocate stock snapshots on every frame/network tick. Catch-up to a due refill needs one refill and deadline advance, not a loop per missed interval.

## Atomic trading contract

`CurrencyTransferService` owns validated transfers between accounts. `TradingService` owns a complete purchase or sale and coordinates the currency operation with an exact-quantity item operation and trader stock. A trade must not call two independently publishing public services in sequence.

Execution occurs serially on the host simulation thread:

1. Resolve the authenticated sender, account, controlled ship, docking state, station, request identity, and expected revisions. Reject changed payloads reusing a request ID.
2. Resolve catalogue membership and calculate the host price. Validate positive quantity, funds, stock/capacity, cargo ownership/availability, and checked totals/revision increments.
3. Prepare the exact resource addition/removal, account changes, stock change, new revisions, and replayable result. Allocate replacement arrays and reserve index capacity before mutation.
4. Capture rollback state for every affected structure, then install all prepared changes without callbacks, publication, asynchronous waits, or filesystem work.
5. If installation fails, restore slots, item/location indexes, quantities, balances, revisions, and request-outcome state. Publish no partial success. Unused runtime item IDs may remain gaps; never rewind the global ID allocator.
6. Once all changes and the successful request outcome are installed, cross the commit boundary. Record/queue the committed aggregate for replication before invoking potentially throwing observers, then publish item confirmations, trader updates, and the result. A subscriber failure must not prevent other viewers from eventually receiving the committed state.

Prevalidation failures leave state unchanged. Failures during mutation restore it. Failures in subscribers or network delivery after commit do not refund or reverse an already committed trade: replay the recorded outcome or resynchronize. This matches the existing item's post-commit publication semantics.

`ItemStore.Restore` only accepts pristine containers, and `Confirm` rejects decreasing revisions; neither is rollback for a live trade. Extend the internal prepared transaction machinery with an explicit rollback-capable, exact-quantity resource operation. Existing `CollectItem` permits partial collection and public `TransferItem` has no requested quantity; composing them is insufficient.

Use the same publication/reentrancy guard for accounts and trading as for item mutations. Every successful observer must see final cargo, stock, and both balances together. Replenishment and other account transfers participate in the same serialized mutation discipline.

The guarantee is in-memory atomicity during the running game. Process-crash durability and transaction journals are out of scope.

## Multiplayer contract

- Add reliable trade commands following `NetworkManager.Stations.cs`, routed through the queued simulation command path. The local host player uses that same validation path.
- Define positional codecs with named numeric field-index constants and strict bounds checks. Only arrays and scalar values may appear in payloads; use numeric references for stations, accounts, ships, item definitions, and entities.
- A request carries the session epoch, numeric ship reference, control generation, trading-session token, request ID, direction, station reference, resource definition index, quantity, and expected account/inventory/trader revisions. The host derives the acting player and account from the sender rather than trusting a supplied payer.
- Opening boarding obtains an authoritative trader baseline and short-lived trading session. Departure, station destruction, control change, disconnect, or world teardown invalidates it. Revalidate docking when executing a queued command, even if it was valid when received.
- The client sends intent, not authoritative prices or balances. Stale revisions reject the trade and refresh the view; do not retry an economic action automatically under changed terms.
- Permit one pending trade per client. Record the request payload and terminal result before publication; an exact duplicate replays it, a changed duplicate is rejected, and older/expired request IDs never execute again. Use bounded history with a monotonic high-water mark scoped to the live session.
- Joining players receive their wallet baseline as part of readiness, independently of whether a ship is currently available. Reconnecting to the same running world binds the retained account to the new peer ID and receives a fresh baseline and per-connection/trading-session token. Preserve the existing shared world/session wire identity; do not replace that identity for other peers on reconnect.
- Publish trade effects as one logical state update for the buyer/seller: validate and stage item confirmation, wallet, and trader state before notifying UI. Coordinate with periodic item replication so an earlier baseline cannot overwrite a completed trade or expose a half-applied aggregate.
- Other current viewers receive revisioned stock/trader-balance updates. Do not broadcast private player balances to unrelated players. Reopening boarding receives a current baseline; malformed, old, or incomplete updates do not partially install.
- Advance the current protocol and relevant data versions/checksums directly. Update all affected callers and fixtures; add no legacy protocol or data fallback.

## Player-facing interaction

Extend the existing boarding menu and `station_boarding_menu.tscn` rather than adding a second docking flow:

- Show the station catalogue in the same inventory grid used for player cargo, with reusable tabs, search, filters, and name sorting. Show available quantity on the cells and unit buy/sell prices in item tooltips. Show player and trader balances, and keep zero-stock entries visible.
- Let the player choose an explicit positive integer quantity (default 1), then buy or sell by picking up an offer/cargo resource and dropping it onto the other participant's inventory, or by Ctrl+left-clicking the source cell. Show the total and matching cargo quantity. Both gestures use the chosen quantity with no automatic partial sizing. Aggregate matching cargo stacks for sales and remove from them deterministically.
- Reuse item icons, tooltips, and cargo presentation through shared inventory scenes. Vendor cells bind numeric resource offers, never invented item entities. Offer pickup is trade intent only: stock is unchanged until the host commits, and drops/rearrangement within the vendor are forbidden. Same-participant drops do not buy or sell. No separate Buy/Sell buttons or offer list are needed.
- Disable trade gestures while the baseline is loading or a request is pending. Cancel carried offers on view remapping, quantity changes, stale snapshots, access loss, and closure. Local eligibility checks improve feedback but never substitute for host validation.
- Show concrete rejection reasons: insufficient player/trader funds, insufficient stock/cargo, trader capacity reached, cargo full, stale state, or trading access lost. Preserve the selection where useful after refresh.
- Closing boarding retains current liftoff behavior. A committed request remains committed if its UI closes before the reply; an uncommitted command must still pass host access checks.

In `PlayerStatsPanel`, add a currency entry using `IconsTwo.Delapouite.MoneyStack`. Read it from the local account, with a separate `long` display cache rather than the existing `double` ship-stat array. Display whole units, update text only when needed, and keep the balance visible through ship absence/death/control changes. An unavailable baseline should display a loading/unknown value rather than a misleading zero.

## Implementation route inside this slice

These tasks follow the playable journey and are not independently completed feature releases:

1. **Enter a generated world and approach an appropriate trader.** Wire authored loadouts/prices, player enrollment and wallet baseline/HUD, explicit system size, shared trader population, and boarding baseline together. A host and client can inspect real station offers and their own starting balances.
2. **Buy and sell a chosen quantity.** Add prepared resource changes, coordinated currency/stock commit and rollback, host requests/results, client aggregate confirmation, and cross-inventory pickup/drop plus Ctrl+left-click trade gestures. Exercise the entire path with two peers, not just service-level calls.
3. **Keep trading while the world changes.** Integrate replenishment, concurrent buyers, stale/duplicate requests, liftoff/destruction, death/control changes, and same-world account reconnect behavior. Include visible recovery from rejected requests.
4. **Prove the complete journey.** Run the acceptance scenarios below against generated worlds and deterministic fixtures using the same population and trade services. Complete all regressions and manual UI checks before declaring the slice done.

## Acceptance and verification

| Scenario | Required result |
| --- | --- |
| Fresh host and client | Both receive their selected loadout grant exactly once and see it in the HUD. A new game starts fresh. |
| Account lifetime | Spending to zero, respawn, ship rebinding, and same-world reconnect do not regrant or move money to a ship. Different players/world instances do not share balances. |
| Identity | A reconnect with a changed peer ID recovers the verified account; invalid claims cannot access another balance; duplicate live binding is rejected. |
| Generated station tiers | Small, medium, and large systems receive basic, advanced, and superior respectively, independent of overall universe size. |
| Resource catalogue | Planets and moons both contribute; duplicates collapse; stars/other systems do not contribute; unloaded bodies still contribute. |
| Purchase and sale | Exact requested quantities move between cargo and stock; both balances change by the host-calculated total; observers see the complete committed state. |
| Stack handling | Merges, splits, several source stacks, inventory growth, and final capacity work correctly. The initial 192 slots are not the maximum; existing inventories can grow to 4096. |
| Rejection | Wrong resource, nonpositive/oversized quantity, missing funds, stock/cargo shortage, trader capacity, full cargo, stale revisions, and arithmetic overflow change nothing. |
| Failure injection | Failure after each installation stage restores items, indexes, stock, balances, revisions, and publication counts. |
| Publication failure | A throwing observer or lost reply leaves one committed trade; replay/resync reports it without charging or delivering again. |
| Concurrent buyers | Two players request the last units from the same revision; only a valid serialized request succeeds and both views converge. |
| Request replay | Identical retry returns its outcome; changed payload with reused ID is rejected; old epoch/control-generation requests never execute. |
| Access changes | Undocking, station destruction, ship death, disconnect, or control change before execution rejects the command without partial effects. |
| Replenishment | Due stock refills to capacity, currency remains unchanged, unloaded living stations replenish, destroyed stations do not, and views refresh. |
| HUD and boarding | Money stays independent of the ship; zero-stock and empty catalogues are understandable; pending/rejection states work and closing the menu cleans up handlers. |

Use focused tests while implementing, followed by the repository runner:

```powershell
python tools/run_tests.py
```

The runner isolates schema-heavy tests to avoid the Newtonsoft validation quota. Update existing catalogue, universe codec, station, loadout, item, and HUD expectations for the current design. Add meaningful transaction, network, and integrated gameplay coverage rather than tests that only mirror field declarations.

Run a deterministic two-peer integration scenario covering grant -> board -> buy -> sell -> competing purchase -> replenish -> reconnect account. Exercise delayed/duplicate replies and a five-player smoke scenario with stable 30 Hz networking; test the ten-player admission boundary. Record ENet and Steam transport validation separately, and do not present one as evidence for the other. Manually check the boarding menu and HUD at the supported 1920x1080 baseline.

Mark any new game-side failure injection or fixture hooks with unique `TEST-SUPPORT`/`TEST-SUPPORT-CLASS` IDs and fully qualified consuming tests, as required by `AGENTS.md`. Keep normal frame/tick paths allocation-conscious and avoid LINQ.

## Completion boundary

The slice is complete when two players can trade local resources at generated stations, observe correct money and stock, continue through replenishment and competing requests, and encounter no partial or duplicated transactions. Currency belongs to each player for the running world's lifetime and appears in `PlayerStatsPanel` independently of the ship.

Deferred work: persistence and save/load, offline cargo preservation, player-to-player trading UI, equipment trading, quality/modifier valuation, dynamic supply/demand prices, trader money regeneration, full universe-population redesign, and generalized ship transfer. The service and ownership boundaries support later work without implementing it now.
