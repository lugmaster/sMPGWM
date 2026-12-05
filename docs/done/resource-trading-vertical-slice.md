# Resource trading vertical slice

Status: stack-container, shared-gesture, and inventory/station review updates implemented, with regression and ENet verification recorded below. Earlier validation results are retained as historical evidence. Steam and larger-session acceptance remain unverified.

## Historical implementation verification (2026-12-04)

These results predate the real-stack trader update and do not verify its new gestures, source identities, or wire format. The original implementation included authored starting currency and resource prices, station loadouts and pricing policy, world-owned accounts and traders, explicit system sizes, prepared exact-quantity transactions with rollback, simulation replenishment, reliable trading requests and aggregate confirmations, reconnect credentials, boarding controls, and the independent wallet HUD.

- `python tools/run_tests.py`: passed all three groups (70, 56, and 1194 tests); the nested Godot run passed 877 cases.
- Transaction coverage includes rollback at each install stage, publication failures, exact stack operations through 4096 slots, overflow and rejection cases, competing buyers, and replenishment.
- Protocol coverage includes host queued purchases/sales, request replay and changed duplicates, liftoff before execution, and malformed/stale aggregate state with no partial installation.
- Account coverage includes zero-balance reconnect, distinct identities, conflicting live bindings, ship destruction, and world-scoped credential invalidation.
- Grid interaction coverage includes exact Ctrl+left-click trades, cross-inventory native drag/drop, click pickup/drop, vendor rearrangement rejection, player-side visual arrangement, search/tab filtering, stale-carry cancellation, pending guards, and unbinding. A graphical input test drives real mouse press/motion/release through Godot for purchases and sales.
- Inspected the rendered boarding menu and wallet HUD at 1920x1080. Capture: `sMPGWM.Tests/TestResults/trading-grid-ui/boarding.png`.
- `python tools/run_trading_transport.py`: passed a separate-process ENet host/client journey through grant, docking, remote buy/sell, last-item competition, replenishment, and same-process reconnect with a changed peer ID and retained account/balance. Report: `sMPGWM.Tests/TestResults/trading-transport/20261204-220531-715635/summary.json`. The fixture arranges docking positions and advances the replenishment deadline explicitly; it uses production population, transactions, RPCs, and readiness. The competing sends are not guaranteed to use the same revision; deterministic same-revision conflict coverage is provided by the transaction tests. Headless runs emit existing DisplayServer key-label warnings.
- Steam transport acceptance, five-player trading cadence smoke test, and ten-player trading admission scenario remain unverified. Host-only and replica tests are not evidence for those transport scenarios.

Historical restock-policy follow-up (before real trader containers): replaced the stock cap with `RestockTargetPerItem`. Funded traders can buy above that target, and replenishment preserves surplus. UI and replica validation accept surplus stock. `python tools/run_tests.py` passed all three groups (70, 56, and 1194 tests), including 883 nested Godot cases. Added coverage for sales before purchases, stock overflow, surplus replication and UI sales, and inactive stations catching up across missed intervals while retaining surplus. The separate-process transport scenario was not rerun for this follow-up.


## Current stack-container update

Traders now own ordinary item containers in the world's `ItemStore`. Their stock is held as real, stack-limited item entities. Player and trader inventories share whole-stack pickup, Ctrl-transfer, split-dialog, and half-stack gestures; currency applies only across the trading boundary. The sections below describe this current design. Validation for this update:

- `python tools/run_tests.py`: passed all three groups (70, 56, and 1195 tests), including 927 nested Godot cases and the graphical station/input scenario. Coverage includes whole-stack trades, exact source identities, half/split-dialog gestures on both sides and ordinary cargo, pending visual destination placement, stale/cancelled interactions, real-container restocking, rollback, and startup/teardown ownership.
- `python tools/run_trading_transport.py --no-build`: passed the separate-process ENet journey with stack-based requests and snapshots. Report: `sMPGWM.Tests/TestResults/trading-transport/20261204-233511-243362/summary.json`. The fixture limitations from the original transport run still apply; Steam was not exercised.
- Inspected updated 1920x1080 boarding and split-dialog rendering. Captures: `sMPGWM.Tests/TestResults/trading-grid-ui/boarding.png` and `sMPGWM.Tests/TestResults/trading-grid-ui/stack-split.png`. Both click pickup/drop and native drag/drop remain supported.

Protocol/data identities advance directly: gameplay protocol 28, universe manifest 5, item catalogues 4.0.0, player loadouts 2.0.0, station loadouts 2.0.0. Persistence remains out of scope.

## Inventory and station review follow-up

The six inventory/trading review findings are addressed in this follow-up:

- Successful trades publish one aggregate confirmation, recording their terminal outcome before publication. Duplicate requests can still recover that outcome without repeating the transaction.
- Other viewers receive a separate positional trader-only snapshot, without their unchanged cargo, equipment, or wallet. Observer updates received during a pending trade are deferred until its aggregate confirmation has installed; stale and inconsistent views remain rejected.
- Valid open trading sessions renew their access deadline during publication without changing tokens or invalidating in-flight commands. Docking, ownership, and station access remain authoritative checks.
- Boarding controls are prepared behind the inventory loading cover, retained across closing/reopening, and detached from model/input subscriptions while closed. Binding/session teardown discards them. Additional trader controls use batched preparation when needed.
- Ordinary inventory and both boarding panes use `InventoryPanePresenter` for equivalent-snapshot suppression and preparation. Feedback-only updates do not rebuild projections or rebind cells. Filters, layout changes, and changed content still invalidate presentation.
- `TradingItemVisuals` owns indexed definition/offer lookup and cached price text. Each trading cell is formatted once per required render instead of performing both ordinary and decorated formatting.

Validation (2026-12-05):

- `python tools/run_tests.py`: all groups passed (70, 56, and 1195 tests), including 938 nested Godot cases and the graphical station/input scenario. Build retains the existing nullable warning in `GameSessionFactoryTests.cs:134`.
- `python tools/run_trading_transport.py --no-build`: both ENet peers passed the grant/docking/buy/sell/competition/replenishment/reconnect journey. Report: `sMPGWM.Tests/TestResults/trading-transport/20261205-000408-514821/summary.json`. The fixture limitations recorded above still apply.
- After final retained-window popup/tooltip cleanup, the focused UI run passed 46 nested Godot tests (no skips): `InventoryOpeningTests`, `StationBoardingLifecycleTests`, `StationBoardingMenuTests`, and `BoardingInventoryScaleTests`. Log: `sMPGWM.Tests/TestResults/boarding-popup-test.log`.

The 4,000-stack boarding test checks retained bindings and access to all 4,032 allocated slots on both sides; it is a correctness/structural optimization check, not a rendered frame-time benchmark. Steam and larger-session performance acceptance remain outside this follow-up.

## Concurrent boarding closure ENet scenario

Run the four-process scenario with:

```powershell
python tools/run_trading_transport.py --scenario closure
```

The host, closing client, trading client, and observer join the same generated station. The scenario drives the production boarding close button (liftoff and unbind) while another participant trades and the observer remains aboard. Test-only execution and outgoing-reply gates enforce the relevant orderings rather than relying on scheduler timing:

- A received trade remains queued while its participant closes boarding and undocks. On release it must reject without changing that participant's wallet or cargo; another participant's trade can still commit.
- A committed trade's original serialized reply is held until its participant closes boarding and its client naturally retries after two seconds. The host also closes boarding while another buyer trades. The delayed reply must finish the pending request without reopening the UI or duplicating the transaction; an explicit duplicate command and duplicate original reply are checked afterward.
- Remaining viewers must converge on authoritative trader state without changes to the observer's private wallet/cargo; reopening must obtain a current baseline while reusing retained controls.

The gates are marked `TEST-SUPPORT` in `NetworkManager.Trading.cs`. Commands, authoritative validation, transactions, liftoff, and released replies still use the production ENet paths. Headless UI signals are used; this does not measure rendered input latency or establish Steam/five-/ten-player performance acceptance.

Validation (2026-12-05):

- `python tools/run_trading_transport.py --scenario closure --timeout 300`: all four participants passed. Report: `sMPGWM.Tests/TestResults/trading-transport/20261205-001731-232886/summary.json`; per-role JSON files in that directory record stage/tick, wallet, cargo, docking, pending request, menu state, and trader view evidence.
- The queued purchase rejected without mutation while the other buyer committed. The later committed purchase remained pending through closure and a natural retry; delivering its original reply cleared pending without reopening boarding. Duplicate command/reply delivery did not repeat the transaction. Reopening reused menu/cell identities and obtained current stock.
- Final authoritative deltas: closing client +1 item / -7 credits; trading client +3 items / -21 credits; station -4 items / +28 credits. Observer wallet/cargo and host wallet remained unchanged. Host remained closed; the observer and trading client remained aboard.
- `python tools/run_trading_transport.py --scenario journey --no-build`: original two-peer journey also passed after sharing its session helpers and extending the runner. Report: `sMPGWM.Tests/TestResults/trading-transport/20261205-001758-364939/summary.json`.
- Final closure logs contain the existing headless key-label messages, with no ENet send error. An initial passing run exposed a fixture-only teardown race; removing its extra post-completion host frames resolved it in the final run. Build retains the existing nullable warning in `GameSessionFactoryTests.cs:134`.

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
| Stock | Each station owns an ordinary item container with real stack identities and the same item stack limits as player cargo. For example, 100 ore with a stack limit of 25 occupies four slots. Stations in the same system share the catalogue, not stock or money. |
| Quantity | A trade moves the selected source stack or the portion explicitly picked up by splitting it. Fulfil the entire carried quantity or reject; never consume matching items from other source slots. |
| Prices | Authored resource base values and a shared buy/sell policy. Prices do not vary with station tier, supply, or demand in this slice. |
| Inventory | Purchases and sales respect the same stack limits, merging, inventory growth, and maximum capacity on both sides. Money remains accessible independently of cargo. |

Current gameplay defaults, adjustable through data:

- Start each trader at its configured restock target for every catalogue resource.
- At each replenishment interval, top up resources below their restock target and preserve stock at or above it. Player sales may raise stock above the target as long as the trader can pay and its ordinary container can accept the items; the target is not a storage cap.
- Both inventories use ordinary container growth up to 4096 slots. A full destination rejects an exact transfer. If restocking deficits cannot fit, preserve the existing inventory and advance to the next scheduled interval rather than retrying every frame.
- Trader currency changes through trades only; it does not replenish automatically.
- Replenishment uses host simulation time, continues for unloaded but living stations, and stops for destroyed stations. No wall-clock/offline catch-up is needed.
- Replenishment occurs before queued trade commands in the selected simulation step. Affected stale quotes are rejected and refreshed, never silently repriced or resized.
- Continue the existing disconnect policy for ships and cargo. Preserving disconnected ships or purchased cargo across reconnects is outside this slice; retain the player's currency account while the world runs.

## Existing implementation and integration points

Paths below are relative to the repository root.

| Existing code | Current responsibility |
| --- | --- |
| `Scripts/WorldSystem/PlayerSession.cs` | Connection/control state is keyed by peer ID; an account reference owns the player's running-world balance independently of that peer ID. |
| `Scripts/WorldSystem/GameWorld.cs` and player spawn paths | Own the account registry and perform first-time enrollment before player readiness. Disconnect removes connection state but retains the account. |
| `Scripts/LoadoutSystem/ILoadout.cs`, `LoadoutDefinition.cs`, `DefinitionLoadout.cs` | Provide authored starting currency through the loadout contract. Account initialization is separate from `Equip`, which may run for ship construction. |
| `Scripts/WorldSystem/GameWorld.SpaceStations.cs` | `GenerateSpaceStations()` places stations and initializes their traders through a shared population service using the world's `ItemStore`. |
| `Scripts/UniverseSystem/UniverseGenerator.cs` | Preserve the explicit system size in `UniverseSystemDefinition` for deterministic station tier selection. |
| `Scripts/UniverseSystem/CelestialResourceCatalogue.cs` | Resolve actual planet/moon game types to resources using the manifest's resource catalogue. This does not depend on visual residency. |
| `Scripts/ItemSystem/ItemStore.cs` | Own item identities and containers. Public transfers support an optional exact quantity; `ItemStore.Resources.cs` prepares rollback-capable transfers across both containers so currency can commit in the same transaction. |
| `Scripts/EquipmentSystem/InventoryEquipmentTransferService.cs` | This is an inventory/equipment UI adapter. Keep currency and trading orchestration out of it. |
| `Scripts/NetworkSystem/NetworkManager.Stations.cs` | Reuse the reliable command, sender validation, control-generation, and request-history patterns. |
| `Scripts/NetworkSystem/NetworkManager.Items.cs` and `Scripts/GamePlaySystem/GameplaySimulation.cs` | Queue trade mutations into the host simulation and coordinate item confirmation with trade results. |
| `Scripts/UiSystem/OverlayMenuSystem/StationBoardingMenu.cs` | Render actual trader and cargo stacks through the same inventory projection, with shared split gestures and host-authoritative trading or trader rearrangement commands. |
| `Scripts/UiSystem/UiCanvas.Stations.cs` | Bind the trader view when boarding; release subscriptions and invalidate trading access on departure or control changes. |
| `Scripts/UiSystem/HudSystem/PlayerStatsPanel.cs` | Display currency from the local account independently of the controlled ship's statistics or existence. |

The `Scripts/` paths in this table are under `sMPGWM.Game/`. Existing in-memory world capture/restoration is context for future persistence, not a save/load deliverable for this slice.

## Authored data

### Player loadouts

Add required `StartingCurrency` to `assets/game_data/loadouts/loadouts.yml` and its schema. Update the loadout parser, validation, implementations, callers, and tests directly. Agent loadouts can explicitly use zero; equipping an agent never creates a player account.

Current tuning: starter `1000`, development `10000`, alien fighter `0`. These values are gameplay tuning, not constants in account creation.

### Station loadouts

Add `assets/game_data/loadouts/station_loadout.yml` and `station_loadout.schema.yml`, loaded through the existing catalogue infrastructure.

```yaml
Version: "2.0.0"
StationLoadouts:
  - Id: basic
    RestockTargetPerItem: 100
    ReplenishmentIntervalSeconds: 300
    StartingCurrency: 5000
  - Id: advanced
    RestockTargetPerItem: 250
    ReplenishmentIntervalSeconds: 180
    StartingCurrency: 15000
  - Id: superior
    RestockTargetPerItem: 500
    ReplenishmentIntervalSeconds: 120
    StartingCurrency: 50000
```

These are initial tuning values. `RestockTargetPerItem` sets initial stock and the replenishment target for each resource. It does not cap stock purchased from players. Each request uses one selected source stack. An automatic destination transfer may merge that quantity into available matching stacks and place the remainder in an empty slot; an explicit cell drop must fit entirely in that cell. `ReplenishmentIntervalSeconds` is configured per station tier and uses host simulation time. World-owned traders replenish even while their station chunk is inactive; skipped deadlines are handled in one step and the next deadline retains the original cadence.

Use the existing universe terminology: `small -> basic`, `medium -> advanced`, `large -> superior`. `large` corresponds to the requested big system. Use `superior` consistently as the loadout ID.

Reject duplicate/missing required loadouts, unknown fields, nonpositive restock targets/intervals, invalid currency, and values that cannot safely convert to simulation ticks. Include these catalogues in startup validation and gameplay compatibility checksums.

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
- Keep trader state world-owned by stable station ID, separate from pooled physical station nodes. Store the loadout reference, ordered catalogue, `InventoryController`, currency account, and next replenishment tick. The item container's revision is also the trader revision, so same-side stack edits invalidate stale quotes.
- Resource stock consists of ordinary item entities in the trader's container. Purchases and sales move items between that container and cargo. Per-resource totals are derived from those stacks for replenishment and reporting; totals do not replace stack identities or authorize removal from unrelated source slots.
- Keep catalogue membership even when quantity is zero. Empty catalogues are valid and show an explicit no-resources state; unresolved or non-resource references are definition errors.
- Share immutable system catalogues where useful, but allocate independent item containers and balances per station.
- Fixtures and production generation call the same trader population service. Fixture data may simplify the world, but must not supply a separate implementation of pricing, account creation, or stock rules.
- Schedule replenishment using simulation deadlines. Do not scan celestial resources, rebuild catalogues, or allocate stock snapshots on every frame/network tick. Catch-up to a due refill needs one refill and deadline advance, not a loop per missed interval.

## Atomic trading contract

`CurrencyTransferService` owns validated transfers between accounts. `TradingService` owns a complete purchase or sale and coordinates the currency operation with an exact-source-stack transfer between cargo and trader containers. A trade must not call two independently publishing public services in sequence.

Execution occurs serially on the host simulation thread:

1. Resolve the authenticated sender, account, controlled ship, docking state, station, request identity, and expected revisions. Reject changed payloads reusing a request ID.
2. Resolve catalogue membership and calculate the host price. Validate positive quantity, funds, source ownership/identity and count, destination acceptance and room, and checked totals/revision increments.
3. Prepare the exact source-stack transfer across both item containers, account changes, new revisions, and replayable result. Preserve the source identity on a whole-stack move to an empty destination; a partial split into an empty destination creates a new identity, while merging retains the destination stack identity. Allocate replacement arrays and reserve index capacity before mutation.
4. Capture rollback state for every affected structure, then install all prepared changes without callbacks, publication, asynchronous waits, or filesystem work.
5. If installation fails, restore slots, item/location indexes, quantities, balances, revisions, and request-outcome state. Publish no partial success. Unused runtime item IDs may remain gaps; never rewind the global ID allocator.
6. Once all changes and the successful request outcome are installed, cross the commit boundary. Record/queue the committed aggregate for replication before invoking potentially throwing observers, then publish item confirmations, trader updates, and the result. A subscriber failure must not prevent other viewers from eventually receiving the committed state.

Prevalidation failures leave state unchanged. Failures during mutation restore it. Failures in subscribers or network delivery after commit do not refund or reverse an already committed trade: replay the recorded outcome or resynchronize. This matches the existing item's post-commit publication semantics.

`ItemStore.Restore` only accepts pristine containers, and `Confirm` rejects decreasing revisions; neither is rollback for a live trade. The prepared resource transfer captures both containers before installation and supports rollback. `CollectItem` permits partial collection, and public `TransferItem` commits and publishes its item changes immediately even when an exact quantity is supplied; composing either with an independently publishing currency transfer is insufficient.

Use the same publication/reentrancy guard for accounts and trading as for item mutations. Every successful observer must see final cargo, stock, and both balances together. Replenishment and other account transfers participate in the same serialized mutation discipline.

The guarantee is in-memory atomicity during the running game. Process-crash durability and transaction journals are out of scope.

## Multiplayer contract

- Add reliable trade commands following `NetworkManager.Stations.cs`, routed through the queued simulation command path. The local host player uses that same validation path.
- Define positional codecs with named numeric field-index constants and strict bounds checks. Only arrays and scalar values may appear in payloads; use numeric references for stations, accounts, ships, item definitions, and entities.
- A request carries the session epoch, numeric ship reference, control generation, trading-session token, request ID, action (purchase, sale, or trader stack rearrangement), station reference, resource definition index, numeric source item identity, quantity, destination slot/expected target identity where applicable, and expected account/inventory/trader revisions. The host derives the acting player and account from the sender rather than trusting a supplied payer.
- Opening boarding obtains an authoritative trader baseline and short-lived trading session. Departure, station destruction, control change, disconnect, or world teardown invalidates it. Revalidate docking when executing a queued command, even if it was valid when received.
- The client sends intent, not authoritative prices or balances. Stale revisions reject the trade and refresh the view; do not retry an economic action automatically under changed terms.
- Permit one pending trade per client. Record the request payload and terminal result before publication; an exact duplicate replays it, a changed duplicate is rejected, and older/expired request IDs never execute again. Use bounded history with a monotonic high-water mark scoped to the live session.
- Joining players receive their wallet baseline as part of readiness, independently of whether a ship is currently available. Reconnecting to the same running world binds the retained account to the new peer ID and receives a fresh baseline and per-connection/trading-session token. Preserve the existing shared world/session wire identity; do not replace that identity for other peers on reconnect.
- Publish trade effects as one logical state update for the buyer/seller: validate and stage item confirmation, wallet, and trader state before notifying UI. Coordinate with periodic item replication so an earlier baseline cannot overwrite a completed trade or expose a half-applied aggregate.
- Other current viewers receive revisioned trader inventory snapshots, including real stack identities/counts and trader balance, at the 30 Hz publication cadence when their observed trader revision changes. They do not need to submit a trade to refresh their UI. Do not broadcast private player balances to unrelated players. Reopening boarding receives a current baseline; malformed, old, or incomplete updates do not partially install.
- Advance the current protocol and relevant data versions/checksums directly. Update all affected callers and fixtures; add no legacy protocol or data fallback.

## Player-facing interaction

Extend the existing boarding menu and `station_boarding_menu.tscn` rather than adding a second docking flow:

- Render actual trader and cargo stacks through the same inventory projection, cell binding, tabs, search, filters, and sorting. Respect each item's stack limit on both sides. Retain the station's resource catalogue separately so sold-out resources remain eligible for sale; do not create fake zero-quantity item slots.
- Left-click or native drag picks up the whole source stack. Dropping across participants buys or sells the carried quantity. Ctrl+left-click immediately transfers the entire source slot to the other participant, applying currency when that participant is the trader. A future personal stash can use the same transfer gesture without currency; no stash is implemented here.
- Shift+left-click opens a small split dialog with a slider and numeric amount, initially half rounded down, range 1 through stack count minus 1. Confirm picks up that portion; cancel leaves inventory unchanged. Shift+right-click directly picks up half rounded down. On single-item stacks, both Shift gestures behave like their corresponding normal click. Shift takes precedence over Ctrl.
- Use the shared split gesture and dialog in ordinary player inventory too. Same-side placement uses ordinary stack splitting/merging and local visual arrangement; it never charges currency. Trader splits are host-authoritative shared item-container edits, so other viewers receive updated stack identities/counts and stale selections are invalidated.
- No global trade-quantity field. To trade one unit from a larger stack, explicitly split/pick up one first. Purchases and sales validate the exact source identity and available quantity, including an exact destination slot for cell drops; background/Ctrl transfers can merge and grow normally. Never silently trade a smaller amount.
- Pickup is intent until placement: cancellation and rejected trades leave source items intact. Display the carried amount and source remainder preview. Disable trade gestures while loading or pending; cancel carried stacks and split dialogs on changed revisions, view remapping, access loss, or closure. Host validation remains authoritative.
- Show concrete rejection reasons: insufficient player/trader funds, missing source stock, ship/trader inventory full, stale state, invalid quantity, or trading access lost. Show unit buy/sell prices in stack tooltips and the selected stack's total while carrying.
- Closing boarding retains current liftoff behavior. A committed request remains committed if its UI closes before the reply; an uncommitted command must still pass host access checks.

In `PlayerStatsPanel`, add a currency entry using `IconsTwo.Delapouite.MoneyStack`. Read it from the local account, with a separate `long` display cache rather than the existing `double` ship-stat array. Display whole units, update text only when needed, and keep the balance visible through ship absence/death/control changes. An unavailable baseline should display a loading/unknown value rather than a misleading zero.

## Implementation route inside this slice

These tasks follow the playable journey and are not independently completed feature releases:

1. **Enter a generated world and approach an appropriate trader.** Wire authored loadouts/prices, player enrollment and wallet baseline/HUD, explicit system size, shared trader population, and boarding baseline together. A host and client can inspect real station offers and their own starting balances.
2. **Buy, sell, and split selected stacks.** Add prepared transfers across both containers, coordinated currency/stock commit and rollback, host requests/results, client aggregate confirmation, and cross-inventory pickup/drop plus Ctrl+left-click trade gestures. Exercise the entire path with two peers, not just service-level calls.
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
| Purchase and sale | The exact selected stack or carried split portion moves between cargo and trader containers; both balances change by the host-calculated total; observers see the complete committed state. |
| Stack handling | Stack limits apply to trader and cargo slots alike: 100 units at a limit of 25 occupy four stacks. Whole-stack transfers preserve identity where possible; splits preserve the source remainder and create a distinct moved identity when placed in an empty slot; merges retain the destination identity. A request never draws from another source slot. Both inventories start at 192 slots and can grow to 4096. |
| Rejection | Wrong resource, nonpositive/oversized quantity, missing funds, source-stack shortage, full cargo or trader inventory, stale revisions, and arithmetic overflow change nothing. |
| Failure injection | Failure after each installation stage restores items, indexes, stock, balances, revisions, and publication counts. |
| Publication failure | A throwing observer or lost reply leaves one committed trade; replay/resync reports it without charging or delivering again. |
| Concurrent buyers | Two players request the same stack from the same revision; only a valid serialized request succeeds and both views converge. Other open viewers receive updates automatically. |
| Request replay | Identical retry returns its outcome; changed payload with reused ID is rejected; old epoch/control-generation requests never execute. |
| Access changes | Undocking, station destruction, ship death, disconnect, or control change before execution rejects the command without partial effects. |
| Replenishment | Due stock below target tops up, surplus stock and currency remain unchanged, unloaded living stations replenish with elapsed simulation time, destroyed stations do not, and views refresh. If all deficits cannot fit, preserve the inventory and advance the deadline to avoid per-frame retries. |
| Shared gestures | Whole-stack pickup and Ctrl-transfer, split-dialog confirmation/cancellation, rounded-down half pickup, single-item fallback, and Shift precedence work in player inventory and on both trading sides. Same-side moves do not change balances. |
| HUD and boarding | Money stays independent of the ship; sold-out and empty catalogues are understandable; pending/rejection states work and closing the menu cleans up handlers. |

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
