# UI and player input

`GamePlayManager` connects the scene's UI, input controller, and player action controller. Singleton dependencies use `InputController.Instance`; ordinary scene nodes still use `GetNode`. Its session state is either `Active` or `Inactive`; opening a window does not change session state or pause the world.

## Responsibilities

| Component | Responsibility |
| --- | --- |
| `UiCanvas` | Exposes four public menu operations and forwards UI requests; receives data through internal gameplay integration methods. |
| `UiWindowManager` | Handles shortcuts and toolbar requests, displays one menu at a time and reports when menus block player controls. |
| `PlayerInputPolicy` | Gates flight controls on session, ship, docking, window and acknowledgement state. Contains no Godot dependencies. |
| `InputController` | Gates continuous movement/combat input, clears outputs when blocked or unfocused, and suppresses mouse attacks over UI. |
| `PlayerActionController` | Accepts hotbar activation requests and checks policy and current input availability before invoking gameplay. |

## Input contexts and keybinding sections

`InputContext` is the shared vocabulary for binding sections and `PlayerInputPolicy`. `InputContextNames` derives the accepted `sectionId` values once from the enum names using snake_case (`AbilityTargeting` becomes `ability_targeting`), so there is no separate handwritten ID list. These enum names therefore form the configuration ID contract. The menu uses the configurable `sectionDisplayName` (such as `Ability Targeting`) only for presentation. Actions sharing a section ID must agree on its display name. User overrides may change display names, bindings, and presentation order, but cannot change an action's section ID.

| Context | Section ID | Default display name | Scope |
| --- | --- | --- | --- |
| `Flight` | `flight` | Flight | Ship controls, fire inputs, and target-switch inputs. |
| `AbilityTargeting` | `ability_targeting` | Ability Targeting | Target confirmation; the existing `Action` binding is reserved here and remains unconsumed. |
| `MenuShortcuts` | `menu_shortcuts` | Menu Shortcuts | Opening/toggling menus, including during flight. |
| `MenuInteraction` | `menu_interaction` | Menu Interaction | Native UI control interaction. |
| `InventoryInteraction` | `inventory_interaction` | Inventory Interaction | Inventory/equipment item manipulation and hotbar editing. |
| `Communications` | `communications` | Communications | Open or cancel station communications, request clearance, land, board and take off. |

Sections appear only when they contain configured actions. Right-click or Escape cancels ability targeting. Primary and secondary fire remain unconsumed.

Bindings must be unique within a context across both binding slots. Communications also checks for conflicts with Flight, Ability Targeting and Menu Shortcuts. The primary communications option can share a hotbar shortcut because the window manager consumes it while the dialogue is open. The same conflict check runs in the menu, configuration loading and save/apply validation.

Contexts are overlapping permissions, not an exclusive mode or a priority stack. `PlayerInputPolicy` retains `CanControlPlayer` as the general gameplay gate. Ability targeting reports its active/release-wait state to the policy: flight movement stays available, while flight pointer actions remain suppressed until release. Inventory availability uses the existing UI editing notifications. `BindingCapture`, `TextEntry`, and `RequiredAcknowledgement` are input restrictions, not keybinding sections; the window manager supplies its current restrictions to the policy's shortcut rule at the event boundary. Focus, authority, and pointer-over-UI checks remain at their existing boundaries.

Cross-context sharing does not itself provide physical-key capture for every action. Existing Godot GUI handling, menu event handling, and the flight-pointer gate still determine delivery. A future configurable interaction must use the policy and define consumption when its context overlaps another.

## Audio settings

The start menu and in-game overlay share the Audio tab. Master controls overall volume. Music and Sound effects adjust their respective buses independently. The sliders preview changes immediately, and zero mutes a bus. Switching tabs keeps the preview active.

Restore Defaults previews the levels from `config.cfg`. Save keeps the current levels. Closing Settings discards any unsaved changes.

## Game settings

The Game tab in both settings menus controls two local range indicators. Save applies the changes. Restore Defaults stages the values from `[ranges]` in `config.cfg`. With `reload_config_on_start = true`, the bundled defaults return on restart.

- **Weapon range** draws a grey circle for each distinct range in the player's primary and secondary fire groups while weapons are online. Projectile range uses speed and flight time.
- **Radar scanner range** draws a blue circle around the local ship in flight and on the navigation map while the scanner is powered. The boundary can lie outside the camera view. Zoom out in flight or zoom in on the ship on the map to see it.

While weapons are online, each green crosshair normally sits where a muzzle's firing line meets the weapon range circle. The crosshairs remain visible when range circles are hidden. A single assigned weapon alternates between both muzzles. With two assigned weapons, each crosshair uses the range of its corresponding weapon. Long-range crosshairs can fall outside the camera view.

Select a hostile ship or station to bring the crosshairs level with its center along the ship's firing direction. Each crosshair stays on its muzzle's line between 30% and 100% of its usual distance. Adjust `min_crosshair_range_fraction` under `[ranges]` in `config.cfg` to change the lower limit. Use `0` for no minimum or `1` to keep the crosshairs at full range. This local display setting leaves shot direction and range unchanged.

In `config.cfg`, the `[ranges]` section controls three independent hostile range indicators in flight. Set each to `"off"`, `"selected_only"` for the selected hostile, or `"all"` for every visible hostile.

- `enemy_engagement` draws an amber circle around each enemy ship at the distance where it can first engage a visible player.
- `enemy_retreat` draws a violet circle around each enemy ship at its normal pursuit limit.
- `enemy_weapons` draws red firing ranges for hostile ships and stations, with each turret centered on its mount.

The starter Vulcan reaches 655 px. The bundled enemy ships use the following distances in pixels across all five tiers.

| Ship | Primary weapon (red) | Engage (amber) | Retreat (violet) |
| --- | ---: | ---: | ---: |
| Fighter | 750 | 1,188 | 1,625 |
| Frigate | 1,000 | 1,313 | 1,813 |
| Destroyer | 1,375 | 1,688 | 2,250 |

Frigate plasma turrets reach 1,000 px. The laser turrets on destroyers and pirate stations reach 1,500 px. Each mount selects its own target.

Each ship detects visible players within `engage_range` and tracks its current target up to `retreat_range`. Squadmates share detections, so a player can draw pursuit from outside an individual ship's circles. Each enemy chooses the closest player the squad can see and keeps that target until the squad loses sight of it. The enemy then chooses the closest remaining player or returns to patrol.

Taking damage from another visible player redirects the ship that was hit. For `damage_alert_ms` after the latest hit (3,000 ms by default), the ship can detect its attacker even beyond the violet circle. Cloaking breaks the lock.

The scanner marks a lowered shield as `(off)` while showing its stored charge. Hits reach the hull until the ship raises its shield.

The `[enemies]` section controls two delays in milliseconds. Both start at detection. After `reaction_time_ms` (150 by default), the ship turns toward the player, raises its shield if available and activates its turrets. The primary weapon tracks positions from `aim_delay_ms` ago (250 by default) and waits for both delays before firing. Changing targets during combat resets only the aim history. Losing the last target lowers the shield and resets both timers.

## Firing and turning

Tap **Primary Fire** or **Secondary Fire** to turn toward the point under the cursor. The ship turns at its normal speed and attempts one shot when aligned, even if you release the button during the turn. Keep holding fire to track the cursor after that first turn.

Hold **Rotate Ship** while firing to shoot along the ship's current heading throughout the turn. Taking manual control of rotation cancels a pending tap.

Light and medium weapons with the same archetype can share a fire group across tiers. Both fire together from separate muzzles at the slower rate. Each shot gains the archetype's `SetBonusPercent` from `weapon_archetypes.yml`. Both weapons must be ready and have enough energy or ammunition. A heavy weapon always fires alone in its group.

If one weapon is also assigned to a group of its own, firing that group alone uses its normal damage and rate. Pressing both triggers together fires the pair once.

## Flight camera

Scroll over the game world to zoom in or out by two percentage points per notch. The default zoom is 68%, with a range of 50% to 100%. The current percentage appears beneath the menu toolbar and disappears one second after the last zoom change. Scrolling over interactive UI or while targeting an ability leaves the camera zoom unchanged.

Hold **Rotate Ship** (right mouse by default) to look ahead toward the cursor. Otherwise, the camera follows the direction of the ship's fixed guns. Strafing and reversing leave the view unchanged. The camera holds its last vertical position through near-horizontal aim and ignores reversals shorter than 100 ms. If you reverse aim mid-pan, the camera slows smoothly before changing direction.

In the `[camera]` section of `config.cfg`, `vertical_look_ahead_percent = 64` gives you 64% of the screen height ahead of the ship at any zoom. Set it to `50` for a centered view.

Increase `vertical_look_ahead_smoothing_seconds` to slow the pan without changing its distance. At the default `0.28`, the camera covers about 95% of the distance in 1.8 seconds. Set it to `0` to skip easing after the 100 ms direction hold.

## Ship targeting and cursors

The normal pointer uses `cursor_none.png`. During flight, `AbilityTargetingController` picks the ship at its displayed position and sets its white outline. With no ability or drone active, the pointer stays normal over the player's own ship and empty space. Hovering a hostile ship gives a red crosshair. Hovering an ally or a neutral gives a light blue crosshair.

During ship targeting, the player's own ship shows a light blue crosshair if eligible. Any ineligible ship shows `cursor_disabled.png`. Over empty space the crosshair is red when the active ability or drone includes `Enemy`, otherwise light blue. Point casts use the area categories. Item placement takes precedence over world targeting.

The grey circle marks casting range. Direct skills outline eligible ships in white and tint the hovered target green. Area skills preview the affected circle and outline eligible ships inside it, including ships beyond casting range if the centre is in range. Delayed Explosion centres the preview on its selected carrier. Teleport shows the ship's hull at the destination. Disruptive Explosion takes one click to launch the orb. Press its hotbar shortcut again to detonate at the orb's current position.

See [Choose direct and area targets](../../../tools/game_data_designer/README.md#choose-direct-and-area-targets) for the `Targets` and `AffectedTargets` fields and the self-only kit rule.

`ShipRuntime.RelationTo` treats the observer as allied to itself. For other ships, faction zero on either side means neutral. Matching nonzero factions are allied and different nonzero factions are hostile. The two keyboard cycles still select hostiles and allies. Neutral contacts can be selected directly.

Visible hostile ships have thin red corner brackets. A selected hostile ship or station has a solid red border. When that target is destroyed, the scanner selects the nearest visible hostile ship in radar range. If there are none, the selection clears. Losing contact through cloaking or distance also clears selection.

Offscreen contacts within powered scanner range use the radar colors of red for hostiles, orange for neutrals, and blue for allies. The selected ship has a larger arrow. Shielded impacts show a ripple, including the hit that breaks the shield. Only unshielded damage triggers a short white flash. Gameplay snapshots and resource updates carry the latest unshielded hit revision and shield contact separately.

Tier 1 enemies have no rank icon. Tiers 2, 3 and 4 use Skoll's Rank1, Rank2 and Rank3 icons respectively. Tier 5 uses Lorc's LaurelCrown. The icon appears in the scanner preview and stays upright at the lower left of the hostile ship's brackets even when unselected.

## Window behavior

`MainGame` keeps the world in a window-filling `SubViewport` and renders UI through the single `UiCanvas` CanvasLayer in the root viewport. The project's `canvas_items` stretch mode keeps UI rendering at the window resolution. Inside `UiCanvas/Root`, scene-tree order defines the UI draw order: `Hudlayer` (including the hotbar), `MenuLayer`, then `ItemPointerOverlay`. These branches are Controls; individual HUD widgets and pointer visuals do not create CanvasLayers or override ordering with Z indices. Pointer visuals and their children ignore mouse input.

`MenuLayer/UiContainer` limits the menu area to the region between 15% and 85% of the UI width and between 11% and 88% of its height. This leaves space for the HUD and lets players drag items between Inventory and the hotbar. The supported UI baseline is 1920x1080. The world SubViewport follows the full-rect viewport container through `stretch = true`.

- Only one menu is visible. A menu shortcut or toolbar icon replaces the current menu in one step. Player controls stay blocked throughout the switch.
- Escape (the default `MainMenu` shortcut) closes the current menu, including Settings. During ability targeting it cancels the pending action and leaves menus closed. With no menu or action to dismiss, Escape opens Main Menu. The Main Menu icon switches directly to Main Menu.
- The Settings close button returns to Main Menu. Other close buttons dismiss the menu.
- `UiCanvas.OpenMenu(id)` opens the requested menu or keeps the current instance if already open. It preserves focus inside the menu and releases outside focus.
- `UiCanvas.CloseMenu(id)` closes the specified menu if active. `ToggleMenu(id)` opens or closes it. `CloseAllMenus()` dismisses the active menu.
- Mouse clicks use Godot 4.6's native focus behavior: buttons retain hover/pressed feedback without a forced keyboard outline. Tab/arrow navigation and Enter/Space activation retain visible keyboard focus across start menus, overlays, HUD buttons, item cells, and message controls. Search takes focus on click; clicking elsewhere releases it, while wheel scrolling preserves it. Decorative controls never receive focus. During flight, Tab, Shift+Tab and Space drive targeting and afterburner without also moving focus or pressing a HUD button. Opening a menu restores keyboard navigation.
- Escape is handled before focused GUI controls can consume it, including after clicking a hotbar button or while editing search text. Other menu shortcuts use unhandled input so text entry retains shortcut letters.
- Menu shortcuts execute once per press and require release before another toggle. Duplicate non-repeat key events and keyboard auto-repeat are ignored. Releases are tracked before GUI handling; disabling navigation or losing application/window focus clears the guards. No timed cooldown is used.
- Closing the menu restores player controls only if the session and other input rules allow it.
- Entering `Inactive` closes the menu and prevents reopening it.
- The HUD stays active while a menu is open. Inventory keeps hotbar buttons available for editing. All menus block hotbar activation.
- Held movement resumes when controls become available. Held combat actions require release and a fresh press.

A `CenterContainer` centers the menu in a vertical-only `ScrollContainer`. Each newly opened menu starts at the top. The scroll container hides when empty so it cannot intercept HUD or world input. Inventory stays in the scene tree while hidden to reuse its controls on the next visit.

Placement changes are immediate. Window dragging, resizing, and modal dialogs are deferred. Items support click pickup/placement and native Godot drag-and-drop. The inventory uses eight columns.

## Inventory view binding

`IconSize` is the shared sizing vocabulary: `Small` uses 24-pixel artwork; inventory and equipment select `Compact` (28-pixel artwork); hotbar slots select `Medium` (40-pixel artwork). `ClickableIcon` adds theme padding to that size and fits textures proportionally into the content area. Centered sizing flags prevent container stretching. Texture dimensions and empty/occupied state do not determine button dimensions. With the current theme, hotbar buttons are 48x48 and inventory/equipment buttons are 36x36. The inventory scroll area is 332x236, fitting eight compact columns and six visible rows. Its vertical scrollbar is always visible, including on filtered tabs with few items. The grid keeps its content width, leaving a gutter before the scrollbar so the last column remains fully visible. Equipment labels use compact 80x28 bounds, and the equipment tabs stay at their content height. The hotbar panel fits its slots plus padding and stays centered 24 pixels above the bottom edge.

`GamePlayManager` binds its inventory, equipment, and single owned transfer service directly through `UiCanvas.BindInventory` during initialization, exposing `IInventoryView`, `IEquipmentView`, and `IItemTransfers` to the UI. The view contracts expose immutable snapshots and committed change notifications; equipment also exposes its slot definitions. UI code receives no concrete inventory/equipment owners or lifetime operations. The transfer contract exposes only validation and commit. Gameplay opens and revokes edit sessions in response to inventory-window and application-focus availability, then passes the session token to the UI; the UI cannot issue sessions through its contracts. Gameplay retains inventory additions and owner disposal, while transfer preparation and installation remain internal to the domain implementation. The window manager announces individual window openings before adding them to the tree and identifies closed windows. Inventory views accept data before `_Ready`, replace editor preview cells, subscribe to committed snapshots, and detach on closure and teardown. Opening a view renders current state immediately; reopening preserves game-owned capacity and UI-owned toolbar choices.

`InventoryProjection` combines catalog-derived category tabs with trimmed, case-insensitive item-name search and Name ascending/descending sorting. The Weapons category groups Light, Medium, and Heavy in that order and supports filtering by size. Name ties retain definition-ID then entity-ID order in both directions. Matching occupied results pack together, followed by genuine empty addresses; hidden items never become drop destinations. A no-match message can coexist with genuine empties, while a full bag with no matches exposes no cells. These operations preserve storage and revisions. Each cell retains an immutable binding with its actual address/slot key, entity expectation, and revision. `ItemGrid` reuses controls during refresh and appends cells on growth. Equipment labels come from domain slot definitions through the existing labeled-icon scene/provider. Generic icons accept opaque bindings without querying gameplay services.

The inventory Weapons category has one Filter dropdown containing separate choices for weapon type and name order. The menu shows the active type and sort with radio checks, and preserves both when switching tabs or reopening the view. During search, weapon type remains selectable while name ordering is disabled. Other inventory categories retain the normal sort dropdown.

The Ship equipment tab includes the Weapon Fixture. The Weapons tab uses a VBox with a centered `icon_with_label` counter above the existing `item_grid.tscn`. The counter shows free/max weapon capacity from the equipment snapshot. Nine weapon cells are retained in a grid with three columns, but only equipped weapons and one empty destination are visible while capacity remains. With no fixture, all weapon cells are hidden; a newly equipped fixture initially reveals one empty cell. The grid's height follows its visible rows, up to three rows. Each weapon uses one UI cell; Light, Medium, and Heavy consume one, two, and three capacity units respectively. Hidden cells retain their stable equipment slot bindings. Transfer eligibility and fixture-removal consequences remain domain rules. UI rendering never moves or unequips items.

Inventory-specific lifecycle and application focus authorize/revoke domain edit sessions independently of other blocking windows. Map alone does not authorize inventory edits. The public canvas boundary remains its four menu operations. Shared item presentation adds resource-loaded textures, neutral missing-icon placeholders, tooltips, and bottom-right quantities through generic `ClickableIcon.SetDisplay` input. Stackable items show quantities including one; nonstackable and empty cells have no badge. Large counts truncate to compact labels through the full `long` range, while tooltips retain exact quantities and configured stack-limit information. The delayed Godot popup uses an input-ignoring themed label and is dismissed on rebinding, focus loss, or closure; `DismissTooltip` also closes tooltips when placement starts. Tooltip data remains available with activation disabled.

`ItemInteractionController` owns one pending source shared by inventory, equipment, and hotbar views, with explicit idle, click-placement, and native-drag modes. It captures location/entity expectations, revisions, edit session, and mapping version; the transfer coordinator owns placement rules. `InventoryMenu` captures the displayed target on press and submits on release, with a pointer-ignoring preview, source highlight, and validated hover feedback. Successful click placement ends carrying; incompatible/full-stack click targets retain it. Source/outside/right clicks, toolbar changes, snapshot refresh, focus loss, closure, and session revocation cancel pending interactions. Placement and cancellation consume pointer events; toolbar clicks still perform their normal operation. Escape closes Inventory and cancels carrying. These internal hooks preserve the four public canvas operations.

`ItemCellBinding` supplies the storage location or hotbar position, entity expectation, and revision for every interactive cell. Cells forward Godot GUI and drag callbacks and tree exit notifications through C# events and delegates registered once at creation. The menu retains source and hover controls directly. While carrying an item, `ItemPointerOverlay` positions the preview and checks which control and binding are under the pointer. A change to either triggers fresh placement feedback, including when a pooled inventory cell changes during scrolling. Hotbar control references are cached. All handlers detach on cell removal or view teardown.

`UiSystem/Items` contains shared visual formatting and icon resolution for inventory, equipment, and the hotbar. Resolution uses the item asset first, then its category asset/key, then a shared placeholder. Native category tabs carry optional resolved icons and stable category-ID metadata. Iconless categories remain text-only. `ResourceLoader` supplies texture caching; views do not maintain parallel texture dictionaries. YAML loading validates icon keys and references from the shared equipment slot definitions before gameplay construction and returns structured errors with source paths.

Transfer hover checks evaluate the two affected locations without creating entities, slot arrays, or global identity sets. Commit revalidates the request, prepares immutable snapshots, verifies global identity uniqueness, installs both owners, then publishes notifications. `InventoryChangePlan` remains internal because its owner/before-snapshot checks protect installation; each `ItemEntity` references its immutable `ItemDefinition` for icons, tooltip content, and stack limits. Definition and category IDs are strings; entity IDs remain typed. `GameplayDefinitions.Initialize()` prepares definitions during startup. Inventory, equipment, hotbar, and UI read the shared `DefinitionSet<ItemDefinition>` and category set through `GameplayDefinitions.Current.Items` and `.ItemCategories`; lookups never load YAML. The sets provide ID lookup and ordered read-only enumeration through `All`. The redundant category-tab model and separate inventory, equipment, and hotbar cell binding records have been removed.

`GamePlayManager` owns and disposes `ItemHotbarController`, which owns its internal twenty-position `ItemHotbarState`. Gameplay hotbar types live in `Scripts/ItemSystem/Hotbar`; the UI control lives in `UiSystem/HudSystem/Hotbar`. UI consumers receive only the controller: it exposes editing, resolution, activation, and a combined change notification for state, inventory, and equipment. Inventory and equipment subscriptions remain active until disposal so unequipped weapon bindings are cleared even without UI listeners. Assignment uses `HotbarAssignmentRequest` with separate `ValidateAssignment` and `Assign` methods; preview and commit share source validation. The state owns immutable binding snapshots, edit sessions, revisions, and publication protection. `HotbarControl` renders slots and forwards clicks. Consumable links sum matching inventory stacks with `long` quantities and retain their definition at zero. Weapon links resolve stable equipment-slot keys on each committed refresh and are cleared when their weapon cell becomes empty, including automatic returns after fixture removal or a capacity reduction. Mock action bindings live in gameplay integration and preserve original action identity through rearrangement. Item activation produces a typed integration request/log; it does not consume items or execute effects. PlayerActionController remains the final activation gate.

While inventory is open in an active, focused session, the menu's click/native drag adapters can assign eligible sources, move/swap existing hotbar entries, or right-click to cancel and clear one position. Assignments replace the destination without changing ownership. Inventory weapons and unsupported categories are rejected. Links cannot transfer into inventory/equipment; outside drops cancel. Hotbar edits use the same short-lived edit session plus hotbar/source revisions. The menu layout leaves the hotbar strip unobstructed within the shared UI canvas. Closing inventory revokes editing immediately, including when Map remains open; activation permissions are independent. Generic ClickableIcon still contains no item services.

Godot controls the drag threshold and preview. Drag payloads contain a single-use opaque token scoped to the controller's edit session. Hover validation is read-only, and drops revalidate through the same transfer coordinator as clicks. Both native drags and click placement use the disabled cursor over invalid destinations, including outside the drop area. Inventory, equipment, hotbar, and station menus release their cursor override when placement ends. Every native drag end clears carrying, including invalid, full-stack, and outside drops. Source state remains authoritative until a successful commit. View/session changes cancel the native drag and invalidate its token immediately. Native release does not also trigger click pickup, and wheel scrolling stays available through the existing inventory scroll container.

The starter equips a Vulcan Mk1 and a blocking shield generator. Cargo starts empty. Hold the first hotbar shortcut to block. Setting `general.use_dev_loadout=true` selects the development preset with a Vulcan Mk2, a Hercules Mk1, a recharging shield generator and development cargo. The hotbar uses the saved layout when available and otherwise starts with the loadout's selected abilities.

`UiCanvas` owns a reusable `ItemPointerOverlay` Control as the last child of its shared UI root, drawing above menus and the hotbar within the same canvas. The overlay owns the carried-item icon, placement label, cursor tracking, and native drag preview construction using Godot's `SetDragPreview`. `InventoryMenu` supplies the icon and contextual text after validating the hovered target, and clears the overlay when interaction ends. Closing or reopening inventory reuses the overlay without retaining the previous pickup. Placement rules and slot highlighting remain in the inventory interaction code.

## Messages and HUD toolbar

The upper-right toolbar shows Messages (including the unread badge), a separator, Inventory, Map and Main Menu. Each icon has a tooltip with its configured shortcut. `MessageMenu` has no default shortcut. `UiCanvas` forwards icon clicks to `UiWindowManager.Activate`. Selecting the active Inventory, Map or Main Menu again closes it. Selecting Messages again reveals the first unread message. Empty HUD anchor space ignores mouse input.

`MessageController` owns messages, read flags, and outstanding acknowledgements for each gameplay manager lifetime and is the boundary to the message UI. Register a `MessageSender`, then call `GamePlayManager.Instance.MessageController.Receive(id, senderId, subject, body, MessageType.NonBlocking)` (or `Blocking`). Nonblocking messages default to no outstanding acknowledgement. Immutable snapshots provide sorted messages and unread totals. Duplicate IDs are no-ops; publication rejects nested writes and isolates observer errors.

The controller connects presentation and the player-input policy. Reading does not acknowledge a message. Pending acknowledgements are derived from message state in arrival order. Inactive gameplay retains history and pending confirmations; activation presents the earliest pending confirmation. Disposal detaches the UI and releases the input gate.

Startup receives exactly one nonblocking System message: `Welcome` / `Welcome, this is test message`. It turns the notification yellow with badge `1` without opening a window. There is no persistence or automatic reseeding on menu open. Each explicit Messages action selects and reveals the first unread in display order, displays its content, and marks only that message read. Without unread messages it retains a valid selection, or picks the newest message. Rows can also be selected individually. Nonblocking arrivals update counts and rows without changing selection, folding, detail scrolling, or gameplay. Zero unread keeps the notification clickable, grey, and without a badge; larger badges use shared compact quantity formatting with exact totals in the tooltip.

`UiCanvas` subscribes to the store for the HUD independently of menu lifetime. It binds recreated windows before tree entry and owns `MessageViewState` (stable selection ID, collapsed sender IDs, and pane scroll positions). Windows subscribe before rendering and detach on close/rebind. Sender groups and message rows are reused by stable ID within the append-only store, preserving keyboard focus through arrivals, selection, and read updates. Binding changes clear those controls. One coalesced deferred update restores scrolling, reveals the requested selection, and marks it read after layout; a binding version discards callbacks from previous bindings. A new selection resets body scrolling; unrelated refreshes preserve it. Sender headers and rows are siblings. Long subjects use ellipsis/full-text tooltips; bodies wrap in an independently bounded vertical scroll pane. Empty or unavailable bindings clear both panes.

`MessageController` tracks blocking arrivals independently of read flags. The pending gate in `PlayerInputPolicy` is set before ordinary menus close. Blocking arrival cancels inventory carrying/native drag, closes every menu (including Main Menu), and displays the arrival with a full HUD/world input barrier. Subsequent blockers queue by arrival sequence; nonblocking arrivals cannot steal selection. Browsing and the ordinary close control are disabled. Manager-level guards reject Escape, shortcuts, toolbar actions, and public canvas close/toggle/replacement attempts. Only an actual pointer click on the footer OK acknowledges one message; keyboard button activation cannot acknowledge. Each OK advances the queue, and the final OK closes Messages without restoring interrupted menus. Controls resume only when session/window policy also allows them. The session stays active, world physics keeps running, and the tree never pauses. Replacing or unbinding the message store during a required acknowledgement throws `InvalidOperationException`; rebinding the same store is a no-op that preserves the requirement. `EndMessageSession` is the separate internal teardown path that releases the presentation lock and detaches the store; the controller releases its input gate.

## Adding features

The public window boundary is `UiCanvas.OpenMenu`, `CloseMenu`, `ToggleMenu`, and `CloseAllMenus`. Window manager operations, HUD configuration and gameplay integration members are internal. Event-forwarding helpers are private. Godot lifecycle overrides remain public.

Window identities and Godot Input Map actions share exactly the same names: `UiWindowId.InventoryMenu`, `MapMenu`, `MainMenu`, and `MessageMenu`. The manager enumerates the enum to derive cached `StringName` values and tracks held actions using enum values. There is no separate action-name list or string switch.

To add a menu, create an inherited `game_overlay_menu.tscn` scene and a script extending `GameOverlayMenu`. Add its enum value, scene creation method, factory case and an identically named Input Map action with the desired hotkey. When renaming an enum value, update the Input Map entry too. `UiBoundaryTests` checks their alignment.

For example, gameplay code holding a canvas reference opens inventory with `canvas.OpenMenu(UiWindowId.InventoryMenu)`.

Route feature requests to the owning gameplay controller: inventory views request item moves, trade views request offer changes, and passive tree views request allocations. Those systems validate and change authoritative state; the views refresh from the resulting state. Keep selections, hover states, and drag previews in the views.

Hotbar buttons and keyboard shortcuts both use `PlayerActionController.RequestHotbarActivation`. The first row defaults to Q, E, R, F, T, 1, 2, 3, 4 and 5. The second row uses Shift with 1 through 0. While a communications option is visible, `UiWindowManager` handles its key before `InputController` receives unhandled shortcuts.
