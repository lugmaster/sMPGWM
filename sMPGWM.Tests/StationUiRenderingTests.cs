using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ParallaxSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Tests.Support;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests;

public static class StationUiRenderingTests
{
    public static async Task Verify(SceneTree tree)
    {
        var viewport = new SubViewport { Size = new Vector2I(1920, 1080), TransparentBg = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        using var inventory = new InventoryController();
        var world = new GameWorld();
        tree.Root.GetNode("Tests").AddChild(world);
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, new("fighter"));
        world.LocalParticipant!.Account = new CurrencyAccount(1, 1000);
        world.LocalParticipant.ControlledShip!.Position = new Vector2(10000000, 10000000);
        var network = new NetworkManager { GameWorld = world };
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "iron_ore", 30);
        try
        {
            var hud = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_hud.tscn").Instantiate<PlayerHud>();
            AddPreviewBackground(viewport);
            viewport.AddChild(hud);
            tree.Root.GetNode("Tests").AddChild(viewport);
            hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var stats = hud.GetNode<PlayerStatsPanel>("StatsAnchor/PlayerStatsPanel");
            stats.Bind(network);
            var communications = hud.GetNode<StationCommunications>("RadarAnchor/StationCommunications");
            var bounds = new Rect2(Vector2.Zero, viewport.Size);
            foreach (var dialogue in new[] { StationDialogue.WeaponsActive, StationDialogue.RequestPermission,
                         StationDialogue.Land, StationDialogue.Board })
            {
                communications.Open(1, "Trading Station", dialogue);
                await DrawFrame(tree);
                var commsRect = communications.GetGlobalRect();
                var radarRect = hud.GetNode<Control>("RadarAnchor/RadarControl").GetGlobalRect();
                Assert.That(bounds.Encloses(commsRect), Is.True, "Communications must fit inside the viewport.");
                Assert.That(commsRect.End.Y, Is.LessThanOrEqualTo(radarRect.Position.Y), "Communications must sit above the radar.");
                AssertPixels(viewport, commsRect);
                Capture(viewport, dialogue == StationDialogue.RequestPermission ? "communications" : "communications-" + dialogue);
            }
            communications.Close();

            var host = new CenterContainer();
            viewport.AddChild(host);
            host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var boarding = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn")
                .Instantiate<StationBoardingMenu>();
            host.AddChild(boarding);
            boarding.Bind(inventory, "Trading Station", network, 1);
            var definitions = GameplayDefinitions.Current.Items.All;
            var count = 0;
            foreach (var resource in definitions)
                if (resource is ResourceItemDefinition) count++;
            var resourceIndices = new int[count];
            using var vendorInventory = new InventoryController();
            var next = 0;
            for (var index = 0; index < definitions.Count; index++)
                if (definitions[index] is ResourceItemDefinition)
                {
                    resourceIndices[next] = index;
                    next++;
                    if (definitions[index].Id != "iron_ore")
                        vendorInventory.ItemStore.CreateItems(vendorInventory.ItemContainer, definitions[index].Id, 100);
                }
            var view = new TraderView(1, 1, 5000, 100, resourceIndices, vendorInventory.InventorySnapshot);
            typeof(NetworkManager).GetProperty("CurrentTrader")!.SetValue(network, view);
            typeof(NetworkManager).GetProperty("TradeFeedback")!.SetValue(network, "");
            typeof(StationTradingMenu).GetMethod("RefreshTrading", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(boarding.Trading, null);
            var vendor = boarding.Trading.GetNode<InventoryContainer>("%Inventories/StationInventory/InventoryContainer");
            Assert.That(vendor.Cells.Count, Is.GreaterThan(0));
            Assert.That(vendor.GetNode<TabBar>("%CategoryTabs").TabCount, Is.GreaterThan(1));
            Assert.That(vendor.GetNode<LineEdit>("FilterToolbar/LineEdit").Visible, Is.True);
            foreach (var cell in vendor.Cells)
            {
                Assert.That(cell.Binding, Is.TypeOf<ItemCellBinding>());
                if (cell.Binding is ItemCellBinding { Entity: not null })
                    Assert.That(cell.TooltipText, Does.Contain("Buy").And.Contain("Sell"));
            }
            Assert.That(boarding.FindChildren("Buy", "Button", true, false).Count, Is.Zero);
            await DrawFrame(tree);
            var panel = boarding.GetNode<Control>("CenterContainer/MenuPanel").GetGlobalRect();
            var station = boarding.Trading.GetNode<Control>("%Inventories/StationInventory").GetGlobalRect();
            var cargo = boarding.Trading.GetNode<Control>("%Inventories/PlayerInventory").GetGlobalRect();
            Assert.That(bounds.Encloses(panel), Is.True, "Boarding must fit inside the viewport.");
            Assert.That(station.End.X, Is.LessThan(cargo.Position.X), "Station inventory must be left of player cargo.");
            Assert.That(boarding.IsVisibleInTree(), Is.True);
            AssertPixels(viewport, panel);
            AssertGridPixels(viewport, vendor.GetNode<Control>("%ItemGrid").GetGlobalRect());
            AssertGridPixels(viewport, boarding.Trading.GetNode<InventoryContainer>("%Inventories/PlayerInventory/InventoryContainer")
                .GetNode<Control>("%ItemGrid").GetGlobalRect());
            Capture(viewport, "boarding");
            foreach (var cell in vendor.Cells)
            {
                if (cell.Binding is not ItemCellBinding { Entity.Count: > 1 }) continue;
                using var split = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = true };
                cell._GuiInput(split);
                break;
            }
            var splitDialog = boarding.Trading.GetNode<StackSplitDialog>("StackSplitDialog");
            Assert.That(splitDialog.Visible, Is.True);
            await DrawFrame(tree);
            var splitContent = splitDialog.GetNode<Control>("Content").GetGlobalRect();
            Assert.That(bounds.Encloses(splitContent), Is.True);
            Assert.That(splitContent.Size.X, Is.InRange(250, 400));
            Assert.That(splitContent.GetCenter().DistanceTo(bounds.GetCenter()), Is.LessThan(2));
            AssertPixels(viewport, splitContent);
            Capture(viewport, "stack-split");
            splitDialog.EmitSignal(StackSplitDialog.SignalName.Canceled);
            await VerifyInventoryCells(tree, viewport, boarding.Trading.GetNode<InventoryContainer>(
                "%Inventories/PlayerInventory/InventoryContainer"));
        }
        finally { viewport.Free(); network.Free(); world.Free(); }
        await VerifyMenus(tree);
        await VerifyEnemyRanks(tree);
        await VerifyRangeIndicators(tree);
        await UiSystem.TradingGestureInputTests.Verify(tree);
    }

    private static async Task VerifyInventoryCells(SceneTree tree, SubViewport viewport, InventoryContainer view)
    {
        var data = GameplayDefinitions.Current;
        var shard = (ShardItemDefinition)data.Items.GetById("pale_cyan_shard");
        var dust = (StardustItemDefinition)data.Items.GetById("red_stardust");
        var flat = data.Modifiers.GetById("weapon_damage_flat");
        var increased = data.Modifiers.GetById("weapon_damage_increased");
        AppliedIngredient[] upgrades =
        [
            new(shard, data.ShardQualities.GetById("ordinary"), [flat, flat, flat]),
            new(shard, data.ShardQualities.GetById("fractured"), [flat]),
            new(dust, data.StardustQualities.GetById("pure"), [increased, increased, increased, increased]),
            new(dust, data.StardustQualities.GetById("faint"), [increased, increased])
        ];
        Assert.That(ItemEntity.TryCreate(ItemEntityId.Create(), data.Items.GetById("hercules_mk5"), 1,
            null, upgrades, out var upgraded), Is.True);
        var items = new ItemEntity?[64];
        items[0] = upgraded;
        var index = 1;
        void AddItems(params string[] ids)
        {
            foreach (var id in ids)
                items[index++] = new ItemEntity(ItemEntityId.Create(), data.Items.GetById(id), 1);
        }
        AddItems("laser_mk1", "vulcan_mk1", "plasma_mk1", "rocket_launcher_mk1", "hercules_mk1",
            "hercules_mk2", "hercules_mk3", "hercules_mk4", "hercules_mk5", "hazardous_rocket_launcher_mk3",
            "mining_laser_mk1", "repairing_laser_mk1", "health_kit", "repair_drone", "psionic_runtime_purge");
        var systems = index;
        AddItems("ion_thruster", "neutron_reactor", "lithium_graphite_battery", "basic_radar_scanner", "basic_tool_fixture");
        var hightech = index;
        AddItems("cloaking_device", "energy_balancer", "psionic_amplifier");
        var neutral = index;
        AddItems("aluminum_hull", "steel_alloy_hull", "steel_hull", "electromagnetic_deflector",
            "lithium_hull", "lithium_alloy_hull", "titanium_hull", "plasma_field_deflector");
        var material = index;
        AddItems("hydrogen");
        items[index++] = new ItemEntity(ItemEntityId.Create(), data.Items.GetById("iron_ore"), 25);
        var ingredients = index;
        foreach (var upgrade in upgrades)
            items[index++] = new ItemEntity(ItemEntityId.Create(), upgrade.Ingredient, 1, upgrade.Quality);
        var visuals = new ItemVisuals();
        view.Bind(new InventoryViewState { AllSort = InventorySort.Custom });
        view.Render(new InventorySnapshot(1, items), visuals);
        await DrawFrame(tree);
        Capture(viewport, "inventory-upgrades", (Rect2I)view.GetParent<Control>().GetGlobalRect());
        var grid = view.GetNode<Control>("%ItemGrid").GetGlobalRect();
        Assert.That(grid.Encloses(view.Cells[47].GetGlobalRect()), Is.True);
        var cell = view.Cells[0];
        var origin = (Vector2I)cell.GlobalPosition;
        Assert.That(((ItemCellBinding)cell.Binding!).Entity, Is.SameAs(upgraded));
        using var image = viewport.GetTexture().GetImage();
        Color Background(int slot)
        {
            var position = (Vector2I)view.Cells[slot].GlobalPosition;
            return image.GetPixel(position.X + 3, position.Y + 20);
        }
        Color GroupBackground(int start, int end)
        {
            var expected = Background(start);
            for (var i = start + 1; i < end; i++)
                Assert.That(Background(i), Is.EqualTo(expected), items[i]!.DefinitionId);
            return expected;
        }
        var untinted = Background(index);
        Assert.That(GroupBackground(neutral, index), Is.EqualTo(untinted));
        Assert.That(new[] { GroupBackground(0, systems), GroupBackground(systems, hightech),
            GroupBackground(hightech, neutral), untinted }, Is.Unique);

        Color Pixel(int x, int y) => image.GetPixel(origin.X + x, origin.Y + y);
        var appearance = ItemCellAppearance.For(upgraded!);
        Assert.That(Pixel(20, 0).ToHtml(), Is.EqualTo(appearance.Frame.ToHtml()));
        Assert.That(Pixel(20, 2).ToHtml(), Is.EqualTo(appearance.InnerFrame.ToHtml()));
        var materialPosition = (Vector2I)view.Cells[material].GlobalPosition;
        var materialBorder = image.GetPixel(materialPosition.X + 20, materialPosition.Y);
        Assert.That(materialBorder.ToHtml(false), Is.EqualTo("e6e6e6"));
        Assert.That(materialBorder, Is.Not.EqualTo(ItemCellAppearance.For(items[1]!).Frame));
        Assert.That(ItemCellAppearance.For(items[material + 1]!).Frame.A, Is.Zero);
        for (var i = 0; i < upgrades.Length; i++)
        {
            var ingredient = ItemCellAppearance.For(items[ingredients + i]!);
            Assert.That(Pixel(7 + i * 8, 7).ToHtml(), Is.EqualTo(ingredient.Frame.ToHtml()));
        }
        view.Render(new InventorySnapshot(2, new ItemEntity?[64]), visuals);
        await DrawFrame(tree);
        Assert.That(view.Cells[0], Is.SameAs(cell));
        Assert.That(cell.HasThemeStyleboxOverride("normal"), Is.False);
        using var empty = viewport.GetTexture().GetImage();
        Assert.That(empty.GetPixel(origin.X + 7, origin.Y + 7), Is.Not.EqualTo(Pixel(7, 7)));
    }

    private static async Task VerifyMenus(SceneTree tree)
    {
        var viewport = new SubViewport { Size = new Vector2I(1920, 1080), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        tree.Root.GetNode("Tests").AddChild(viewport);
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var network = new NetworkManager { GameWorld = world };
        try
        {
            var start = GD.Load<PackedScene>("res://scenes/start_scene.tscn").Instantiate();
            viewport.AddChild(start);
            await DrawFrame(tree);
            Capture(viewport, "start");
            start.GetNode<Button>("StartMenu/%HostButton").EmitSignal(Button.SignalName.Pressed);
            start.GetChild<Control>(-1).GetNode<Button>("%HostLanGameButton").EmitSignal(Button.SignalName.Pressed);
            await DrawFrame(tree);
            var hostPanel = start.GetChild<Control>(-1).GetNode<Control>("CenterContainer/MenuPanel");
            Assert.That(new Rect2(Vector2.Zero, viewport.Size).Encloses(hostPanel.GetGlobalRect()), Is.True);
            Capture(viewport, "host");
            start.Free();

            AddPreviewBackground(viewport);
            world.InstallUniverse(UniverseGenerator.GenerateDefault());
            world.BindLocalPeer(1);
            world.EnrollPlayer(1, "test:menus");
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.LocalParticipant!.ControlledShip!;
            var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
            viewport.AddChild(canvas);
            using var transfers = new InventoryEquipmentTransferService(ship.InventoryController, ship.EquipmentController);
            using var hotbar = new ItemHotbarController(ship.InventoryController, ship.EquipmentController, transfers);
            canvas.BindGameplay(network);
            canvas.BindInventory(ship.InventoryController, ship.EquipmentController, transfers);
            canvas.BindHotbar(hotbar, Array.Empty<IconDefinition>());
            canvas.SetNavigationEnabled(true);
            await VerifyToolbar(tree, viewport, canvas);
            await VerifyPlayerStats(tree, viewport, canvas.GetNode<PlayerStatsPanel>("%PlayerHud/%PlayerStatsPanel"));
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            await DrawFrame(tree);
            Capture(viewport, "equipment");
            var row = canvas.GetNode<Control>("%MenuHost/WindowScroll/WindowRow");
            var menu = row.GetChild<InventoryMenu>(0);
            var area = canvas.GetNode<Control>("%UiContainer");
            AssertShipLayout(menu, area);
            await VerifyInventoryFocus(tree, viewport, canvas, menu, transfers);
            Assert.That(area.GetGlobalRect().Intersects(canvas.GetNode<Control>("%PlayerHud/%PlayerStatsPanel").GetGlobalRect()), Is.False);
            Assert.That(area.GetGlobalRect().Intersects(canvas.GetNode<Control>("%PlayerHud/%HotbarControl").GetGlobalRect()), Is.False);
            var tabs = menu.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer");
            tabs.CurrentTab = 1;
            await DrawFrame(tree);
            AssertShipLayout(menu, area);
            Capture(viewport, "weapons");
            tabs.CurrentTab = 2;
            await DrawFrame(tree);
            AssertShipLayout(menu, area);
            Capture(viewport, "tools");
            tabs.CurrentTab = 4;
            await DrawFrame(tree);
            AssertShipLayout(menu, area);
            Capture(viewport, "stats");
            var session = transfers.OpenEditSession();
            canvas.SetInventoryEditSession(session);
            EquipAbilities(ship, transfers, session);
            tabs.CurrentTab = tabs.GetTabIdxFromControl(tabs.GetNode<Control>("Abilities"));
            await DrawFrame(tree);
            AssertShipLayout(menu, area);
            ClickableIcon? mining = null;
            foreach (var cell in tabs.AbilityCells)
            {
                Assert.That(cell.GetParent(), Is.TypeOf<GridContainer>());
                Assert.That(cell.IconTexture, Is.Not.Null);
                Assert.That(cell.IsVisibleInTree(), Is.True);
                var frame = cell.GetNode<PanelContainer>("Frame");
                var title = cell.GetNode<Label>("Title");
                Assert.That(frame.Size.X, Is.EqualTo(frame.Size.Y));
                Assert.That(frame.Size.X, Is.LessThan(tabs.Cells[0].Size.X));
                Assert.That(frame.GetRect().End.Y, Is.LessThanOrEqualTo(title.Position.Y));
                Assert.That(title.Text, Is.EqualTo(((ItemCellBinding)cell.Binding!).ShortcutName));
                if (cell.Binding is ItemCellBinding { SlotKey: "tool_1" }) mining = cell;
            }
            Assert.That(mining, Is.Not.Null);
            var destination = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons[0];
            Assert.That(area.GetGlobalRect().Intersects(destination.GetGlobalRect()), Is.False,
                $"Ship menu {area.GetGlobalRect()} must leave the top hotbar row {destination.GetGlobalRect()} accessible during editing.");
            DragAbility(viewport, mining!.GetNode<Label>("Title"), destination);
            Assert.That(hotbar.Entries[0], Is.EqualTo(new ToolHotbarBinding("tool_1")));
            await DrawFrame(tree);
            Capture(viewport, "abilities");
            canvas.SetInventoryEditSession(0);
            transfers.RevokeEditSession();
            canvas.OpenMenu(UiWindowId.MapMenu);
            var map = row.GetChild<MapMenu>(-1);
            await DrawFrame(tree);
            Assert.That(map.GetGlobalRect(), Is.EqualTo(area.GetGlobalRect()));
            Capture(viewport, "map");
            await VerifyActiveEffects(tree, viewport, canvas.GetNode<PlayerStatsPanel>("%PlayerHud/%PlayerStatsPanel"),
                ship.ShipRuntime, map.GetGlobalRect());
            canvas.OpenMenu(UiWindowId.MainMenu);
            await DrawFrame(tree);
            Capture(viewport, "main");
            row.GetChild<MainMenu>(-1).GetNode<Button>("%ContentContainer/Settings").EmitSignal(Button.SignalName.Pressed);
            await DrawFrame(tree);
            Capture(viewport, "settings");
            var settings = row.GetChild<SettingsOverlayMenu>(-1);
            Assert.That(area.GetGlobalRect().Encloses(settings.GetGlobalRect()), Is.True);
            var settingsTabs = settings.GetNode<TabContainer>("%ContentContainer/SettingsTabMenu");
            settingsTabs.CurrentTab = settingsTabs.GetTabIdxFromControl(settingsTabs.GetNode<Control>("Game"));
            await DrawFrame(tree);
            Assert.That(settingsTabs.GetGlobalRect().Encloses(settingsTabs.GetNode<Control>("Game/PlayerRadarRange").GetGlobalRect()), Is.True);
            Capture(viewport, "settings-game");
            canvas.CloseAllMenus();
            await VerifyShipScanner(tree, viewport, canvas, world, ship);
            tabs.CurrentTab = 0;
            viewport.Size = new Vector2I(2560, 1080);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            await DrawFrame(tree);
            AssertShipLayout(menu, area);
            canvas.UnbindInventory();
        }
        finally { viewport.Free(); network.Free(); }
    }

    private static async Task VerifyInventoryFocus(SceneTree tree, SubViewport viewport, UiCanvas canvas,
        InventoryMenu menu, InventoryEquipmentTransferService transfers)
    {
        void SetEditing(bool available)
        {
            transfers.RevokeEditSession();
            canvas.SetInventoryEditSession(available ? transfers.OpenEditSession() : 0);
        }

        var inventory = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
        var sort = inventory.GetNode<OptionButton>("FilterToolbar/SortSelector");
        var filter = inventory.GetNode<MenuButton>("FilterToolbar/WeaponFilter");
        var tabs = inventory.GetNode<TabBar>("%CategoryTabs");
        var panel = menu.GetNode<PanelContainer>("CenterContainer/MenuPanel");
        var hotbar = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl;
        var embedded = viewport.GuiEmbedSubwindows;
        viewport.GuiEmbedSubwindows = true;
        canvas.InventoryEditAvailabilityChanged += SetEditing;
        try
        {
            SetEditing(true);
            await DrawFrame(tree);
            var bounds = panel.GetGlobalRect();
            var grid = inventory.GetNode<ItemGrid>("%ItemGrid");
            var gridBounds = grid.GetGlobalRect();
            var search = inventory.GetNode<LineEdit>("FilterToolbar/LineEdit");
            var searchBounds = search.GetGlobalRect();
            async Task CheckLayout(string step)
            {
                await DrawFrame(tree);
                Assert.That(panel.GetGlobalRect(), Is.EqualTo(bounds), step);
                Assert.That(grid.GetGlobalRect(), Is.EqualTo(gridBounds), step);
                Assert.That(search.GetGlobalRect(), Is.EqualTo(searchBounds), step);
            }

            Assert.That(sort.GetItemText((int)InventorySort.TypeAndTier), Is.EqualTo("Type and Tier"));
            Assert.That(sort.Selected, Is.EqualTo((int)InventorySort.TypeAndTier));
            sort.ShowPopup();
            await CheckLayout("Sort dropdown open");
            Assert.That(sort.GetPopup().Visible, Is.True);
            Capture(viewport, "inventory-sort");
            sort.GetPopup().Hide();
            for (var i = 1; i < tabs.TabCount; i++)
                if (tabs.GetTabMetadata(i).AsString() == "weapons") tabs.CurrentTab = i;
            await CheckLayout("Weapons tab");
            Capture(viewport, "inventory-weapons", (Rect2I)inventory.GetGlobalRect());
            filter.ShowPopup();
            await CheckLayout("Weapon filter open");
            Assert.That(filter.GetPopup().Visible, Is.True);
            Capture(viewport, "inventory-filter");
            var popup = filter.GetPopup();
            Assert.That(inventory.GetGlobalRect().Encloses(new Rect2(popup.Position, popup.Size)), Is.True);
            canvas._Notification((int)Node.NotificationWMWindowFocusOut);
            await CheckLayout("Popup took window focus");
            canvas._Notification((int)Node.NotificationWMWindowFocusIn);
            filter.GetPopup().Hide();
            canvas._Notification((int)Node.NotificationApplicationFocusOut);
            await CheckLayout("Game lost focus");
            Assert.That(hotbar.Icons[^1].Disabled, Is.True);
            canvas._Notification((int)Node.NotificationApplicationFocusIn);
            await CheckLayout("Game regained focus");
            Assert.That(hotbar.Icons[^1].Disabled, Is.False);
        }
        finally
        {
            canvas.InventoryEditAvailabilityChanged -= SetEditing;
            inventory.DismissPopups();
            tabs.CurrentTab = 0;
            SetEditing(false);
            viewport.GuiEmbedSubwindows = embedded;
        }
    }

    private static void DragAbility(SubViewport viewport, Control source, Control target)
    {
        viewport.NotifyMouseEntered();
        var start = source.GetGlobalRect().GetCenter();
        var end = target.GetGlobalRect().GetCenter();
        using var motion = new InputEventMouseMotion { Position = start, GlobalPosition = start };
        using var button = new InputEventMouseButton
        {
            Position = start, GlobalPosition = start, ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left
        };
        viewport.PushInput(motion, true);
        viewport.PushInput(button, true);
        motion.ButtonMask = MouseButtonMask.Left;
        motion.Relative = new Vector2(24, 0);
        motion.GlobalPosition = motion.Position = start + motion.Relative;
        viewport.PushInput(motion, true);
        Assert.That(viewport.GuiIsDragging(), Is.True);
        motion.Relative = end - motion.Position;
        motion.GlobalPosition = motion.Position = end;
        viewport.PushInput(motion, true);
        Assert.That(viewport.GuiGetHoveredControl(), Is.SameAs(target), viewport.GuiGetHoveredControl()?.GetPath().ToString());
        button.GlobalPosition = button.Position = end;
        button.Pressed = false;
        button.ButtonMask = 0;
        viewport.PushInput(button, true);
        viewport.NotifyMouseExited();
    }

    private static void EquipAbilities(ShipController ship, InventoryEquipmentTransferService transfers, ulong session)
    {
        var equipment = ship.EquipmentController;
        var inventory = ship.InventoryController;
        var store = equipment.ItemStore;
        var slots = equipment.ItemContainer;
        ItemFixture.MoveAway(store, slots, equipment.FindSlot("weapon_2"), equipment.FindSlot("hightech_slot_1"), equipment.FindSlot("tool_fixture"));
        ItemFixture.Place(store, slots, equipment.FindSlot("tool_fixture"), "advanced_tool_fixture");
        ItemFixture.Place(store, slots, equipment.FindSlot("hightech_slot_1"), "short_range_teleporter");
        var amplifier = ItemFixture.Place(store, slots, equipment.FindSlot("hightech_slot_2"), "psionic_amplifier");
        var position = 0;
        foreach (var entry in inventory.InventorySnapshot.Occupied)
        {
            if (entry.Entity.ItemDefinition is not PsionicRuntimeItemDefinition) continue;
            Assert.That(transfers.Transfer(new(session, ItemCellAddress.Inventory(entry.Address), entry.Entity.Id,
                ItemCellAddress.Equipment("hightech_slot_2"), amplifier.Id, inventory.Revision, equipment.Revision,
                RuntimeSlot: position++)), Is.EqualTo(TransferResult.Success));
            if (position == 3) break;
        }
        ItemFixture.Place(store, slots, equipment.FindSlot("tool_1"), "mining_laser_mk1");
        ItemFixture.Place(store, slots, equipment.FindSlot("tool_2"), "repairing_laser_mk1");
        foreach (var id in new[] { "mining_kit", "weapon_kit", "repair_drone", "shield_stabilizing_drone", "battery_drones" })
            Assert.That(equipment.SetConsumable(id, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
    }

    private static async Task VerifyPlayerStats(SceneTree tree, SubViewport viewport, PlayerStatsPanel stats)
    {
        Capture(viewport, "player-stats", (Rect2I)stats.GetGlobalRect());
        var capture = !string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("SMPGWM_STATION_UI_CAPTURE"));
        var embed = viewport.GuiEmbedSubwindows;
        if (capture) viewport.GuiEmbedSubwindows = true;
        viewport.NotifyMouseEntered();
        foreach (Control bar in stats.GetNode<Container>("%BarContainer").GetChildren())
        {
            VerifyHover(bar, bar.GetNode<Label>("%NameLabel"));
            VerifyHover(bar, bar.GetNode<Label>("%ValueLabel"));
            if (capture) await CaptureTooltip(bar.Name.ToString());
        }
        var row = stats.GetNode<GridContainer>("%GridContainer");
        Assert.That(row.GetChildCount(), Is.EqualTo(row.Columns));
        foreach (Control entry in row.GetChildren())
        {
            var icon = entry.GetNode<Control>("Icon");
            var value = entry.GetNode<Label>("Value");
            Assert.That(icon.Position.X, Is.Zero);
            Assert.That(value.Position.X, Is.GreaterThanOrEqualTo(icon.Size.X));
            Assert.That(value.HorizontalAlignment, Is.EqualTo(HorizontalAlignment.Left));
            Assert.That(stats.GetGlobalRect().Encloses(entry.GetGlobalRect()), Is.True);
            VerifyHover(entry, icon);
            VerifyHover(entry, value);
            if (capture) await CaptureTooltip(entry.GetIndex().ToString());
        }
        viewport.NotifyMouseExited();
        if (capture) viewport.GuiEmbedSubwindows = embed;

        async Task CaptureTooltip(string name)
        {
            await tree.ToSignal(tree.CreateTimer(.65), Godot.Timer.SignalName.Timeout);
            await DrawFrame(tree);
            Capture(viewport, "player-stats-" + name, new Rect2I(0, 0, 720, 300));
        }

        void VerifyHover(Control owner, Control part)
        {
            var point = part.GetGlobalRect().GetCenter();
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            viewport.PushInput(motion, true);
            Assert.That(viewport.GuiGetHoveredControl(), Is.SameAs(owner), part.GetPath().ToString());
            Assert.That(owner.GetTooltip(), Is.Not.Empty);
        }
    }

    private static async Task VerifyToolbar(SceneTree tree, SubViewport viewport, UiCanvas canvas)
    {
        var toolbar = canvas.GetNode<MenuToolbarControl>("%PlayerHud/%MenuToolbar");
        var messages = toolbar.GetNode<Button>("%NotificationIcon");
        var buttons = toolbar.GetNode<Control>("%MenuButtonContainer");
        var away = new Vector2(100, 900);
        viewport.NotifyMouseEntered();
        await DrawFrame(tree);
        var collapsed = toolbar.GetGlobalRect();
        var icon = messages.GetGlobalRect();
        Assert.That(collapsed.Encloses(icon), Is.True);
        Assert.That(collapsed.Size.X, Is.LessThan(icon.Size.X + 10));
        Assert.That(buttons.IsVisibleInTree(), Is.False);
        Capture(viewport, "hud");

        canvas.ShowCameraZoom(.68f);
        await DrawFrame(tree);
        var zoom = canvas.GetNode<Label>("%PlayerHud/%ZoomLevel");
        Assert.That(zoom.IsVisibleInTree(), Is.True);
        Assert.That(zoom.GetGlobalRect().Position.Y, Is.GreaterThan(collapsed.End.Y));
        Assert.That(zoom.GetGlobalRect().End.X, Is.EqualTo(collapsed.End.X));
        Assert.That(toolbar.GetGlobalRect(), Is.EqualTo(collapsed));
        MovePointer(zoom.GetGlobalRect().GetCenter());
        Assert.That(canvas.IsPointerOverInteractiveUi(), Is.False);
        Capture(viewport, "hud-zoom", new Rect2I(viewport.Size.X - 200, 0, 200, 128));

        MovePointer(icon.GetCenter());
        Assert.That(viewport.GuiGetHoveredControl(), Is.SameAs(messages));
        Assert.That(toolbar.IsProcessing(), Is.True);
        toolbar._Process(.1);
        Assert.That(buttons.IsVisibleInTree(), Is.False);
        using var click = new InputEventMouseButton
        {
            Position = icon.GetCenter(), GlobalPosition = icon.GetCenter(), ButtonIndex = MouseButton.Left, Pressed = true
        };
        viewport.PushInput(click, true);
        click.Pressed = false;
        viewport.PushInput(click, true);
        Assert.That(canvas.HasBlockingWindow, Is.True);
        canvas.CloseAllMenus();
        MovePointer(away);
        Assert.That(canvas.IsPointerOverInteractiveUi(), Is.False);
        Assert.That(toolbar.IsProcessing(), Is.False);

        MovePointer(icon.GetCenter());
        await tree.ToSignal(tree.CreateTimer(.55), Godot.Timer.SignalName.Timeout);
        await DrawFrame(tree);
        Assert.That(buttons.IsVisibleInTree(), Is.True);
        Assert.That(toolbar.GetGlobalRect().Encloses(buttons.GetGlobalRect()), Is.True);
        Assert.That(messages.GetGlobalRect(), Is.EqualTo(icon));
        var inventory = buttons.GetNode<Button>("InventoryButton");
        MovePointer(inventory.GetGlobalRect().GetCenter());
        Assert.That(viewport.GuiGetHoveredControl(), Is.SameAs(inventory));
        await DrawFrame(tree);
        Assert.That(toolbar.IsProcessing(), Is.False);
        Capture(viewport, "toolbar-expanded");
        MovePointer(away);
        await tree.ToSignal(tree.CreateTimer(.4), Godot.Timer.SignalName.Timeout);
        await DrawFrame(tree);
        Assert.That(buttons.IsVisibleInTree(), Is.False);
        Assert.That(toolbar.GetGlobalRect(), Is.EqualTo(collapsed));
        Assert.That(toolbar.IsProcessing(), Is.False);
        viewport.NotifyMouseExited();

        void MovePointer(Vector2 position)
        {
            using var motion = new InputEventMouseMotion { Position = position, GlobalPosition = position };
            viewport.PushInput(motion, true);
        }
    }

    private sealed class ScanSource : IScannerSummarySource
    {
        public ScannerSummary? ScannerSummary { get; set; }
    }

    private static async Task VerifyEnemyRanks(SceneTree tree)
    {
        var viewport = new SubViewport { Size = new(1050, 300), TransparentBg = true, World2D = new World2D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        tree.Root.GetNode("Tests").AddChild(viewport);
        try
        {
            var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
            viewport.AddChild(world);
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var observer = world.Players[1].ControlledShip!;
            observer.Teleport(new(385, 500), 0, Vector2.Zero);
            using var sensors = new ShipSensorController(world);
            sensors.Bind(observer);
            var hud = new CanvasLayer();
            viewport.AddChild(hud);
            hud.AddChild(new TargetBracketControl { ShipSensorController = sensors, Size = viewport.Size });
            var scanner = GD.Load<PackedScene>("res://scenes/ui/player_hud/scanner_control.tscn").Instantiate<ScannerControl>();
            hud.AddChild(scanner);
            scanner.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            scanner.Position = new(770, 22);
            scanner.Size = new(256, 256);
            var source = new ScanSource();
            scanner.Bind(sensors, source);
            var icon = scanner.GetNode<TextureRect>("ScannerImage/TargetIcon");
            var energyBar = scanner.GetNode<ProgressBar>("EnemyEnergyBar");
            var summaries = new ScannerSummaryService();
            IconDefinition?[] ranks = [null, IconsTwo.Skoll.Rank1, IconsTwo.Skoll.Rank2, IconsTwo.Skoll.Rank3, IconsTwo.Lorc.LaurelCrown];
            var fighters = new ShipController[ranks.Length];
            for (var i = 0; i < fighters.Length; i++)
                fighters[i] = world.SpawnHostileShip(i == 0 ? "alien_fighter" : $"alien_fighter_t{i + 1}",
                    new(85 + i * 150, 140), i * Mathf.Pi / 4, 2);

            for (var i = fighters.Length - 1; i >= 0; i--)
            {
                var target = fighters[i];
                sensors.SelectAt(target.DisplayedPosition);
                Assert.That(sensors.ScanTarget, Is.SameAs(target));
                source.ScannerSummary = summaries.GetSummary(target);
                await DrawFrame(tree);
                Assert.That(scanner.IsVisibleInTree(), Is.True);
                var energy = target.ShipRuntime.Energy;
                var stats = scanner.GetNode<Label>("Stats");
                Assert.That(stats.Text, Does.Contain(" (off)")
                    .And.Contain($"Energy {energy.Current:F0}/{energy.Capacity:F0}"));
                Assert.That(energyBar.IsVisibleInTree(), Is.True);
                Assert.That(energyBar.Value, Is.EqualTo(energy.Current));
                Assert.That(energyBar.MaxValue, Is.EqualTo(energy.Capacity));
                Assert.That(energyBar.Position.Y, Is.GreaterThanOrEqualTo(stats.GetRect().End.Y));
                Assert.That(icon.Texture, Is.SameAs(ranks[i]?.IconTexture));
                Assert.That(icon.IsVisibleInTree(), Is.EqualTo(i != 0));
                if (i == fighters.Length - 1)
                {
                    Capture(viewport, "enemy-ranks");
                    AssertBracketRanks(viewport, fighters);
                    Assert.That(target.ShipRuntime.TrySpendEnergy(energy.Current / 3), Is.True);
                    scanner._Process(.1);
                    Assert.That(energyBar.Value, Is.EqualTo(target.ShipRuntime.Energy.Current).Within(1e-6));
                    Assert.That(energyBar.Value, Is.LessThan(energyBar.MaxValue));
                }
            }
        }
        finally { viewport.Free(); }
    }

    private static async Task VerifyRangeIndicators(SceneTree tree)
    {
        var viewport = new SubViewport { Size = new(2048, 1680), TransparentBg = true, World2D = new World2D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        tree.Root.GetNode("Tests").AddChild(viewport);
        var config = ConfigLoader.Instance;
        using var player = config.GetValue("ranges", "player");
        using var enemies = config.GetValue("ranges", "enemy_weapons");
        using var engagement = config.GetValue("ranges", "enemy_engagement");
        using var retreat = config.GetValue("ranges", "enemy_retreat");
        try
        {
            var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
            viewport.AddChild(world);
            TestWorldContext.InstallPirateStations(world, 1);
            var station = world.SpaceStations[0];
            // Keep the station's turret arcs clear of the sampled player weapon arc.
            var position = station.Position - Vector2.Right * 1350;
            world.BindLocalPeer(1);
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.LocalParticipant!.ControlledShip!;
            var equipment = ship.EquipmentController;
            var primary = equipment.EquipmentSnapshot.Slots[equipment.FindSlot("weapon_1")]!;
            var playerRange = (float)primary.WeaponExecutionPlan!.Definition.Range;
            ship.Teleport(position, 0, Vector2.Zero);
            var hostile = world.SpawnHostileShip("alien_fighter", position - Vector2.Right * 1100, 0, 2);
            using var sensors = new ShipSensorController(world);
            sensors.Bind(ship);
            var center = (Vector2)viewport.Size * .5f;
            const float zoom = .2f;
            var projection = new Transform2D(Vector2.Right * zoom, Vector2.Down * zoom, center - position * zoom);
            viewport.CanvasTransform = projection;
            var hud = new CanvasLayer();
            viewport.AddChild(hud);
            hud.AddChild(new TargetBracketControl { ShipSensorController = sensors, Size = viewport.Size });

            await CheckFlight(false, false, ("off", false, false), ("off", false), ("off", false));
            sensors.SelectAt(hostile.DisplayedPosition);
            Assert.That(sensors.ScanTarget, Is.SameAs(hostile));
            await CheckFlight(true, true, ("off", false, false), ("selected_only", true), ("off", false));
            await CheckFlight(true, true, ("off", false, false), ("off", false), ("selected_only", true));
            await CheckFlight(true, true, ("selected_only", true, false), ("off", false), ("off", false));
            sensors.SelectAt(station.Position);
            Assert.That(sensors.SelectedTarget?.Station, Is.SameAs(station));
            await CheckFlight(true, true, ("selected_only", false, true), ("selected_only", false), ("selected_only", false));
            await CheckFlight(true, true, ("all", true, true), ("all", true), ("all", true));
            Capture(viewport, "flight-ranges");
            hostile.ShipRuntime.SetFaction(ship.ShipRuntime.FactionId);
            await CheckFlight(false, true, ("all", false, true), ("all", false), ("all", false));

            const float flightZoom = .68f;
            viewport.CanvasTransform = new Transform2D(Vector2.Right * flightZoom, Vector2.Down * flightZoom, center - position * flightZoom);
            sensors.SelectAt(position);
            await CheckCrosshairs(playerRange);
            using var showRange = new Godot.Collections.Dictionary { ["weapons"] = true, ["radar"] = true };
            config.SetValue("ranges", "player", showRange);
            RangeSettings.Load(config);
            await CheckCrosshairs(playerRange);
            Capture(viewport, "weapon-crosshairs", new Rect2I((Vector2I)center - new Vector2I(50, 80), new Vector2I(570, 160)));
            hostile.Teleport(position + new Vector2(400, -78), Mathf.Pi / 5, Vector2.Zero);
            hostile.ShipPresentation.Snap();
            sensors.SelectAt(hostile.DisplayedPosition);
            Assert.That(sensors.ScanTarget, Is.SameAs(hostile));
            await CheckCrosshairs(playerRange);
            hostile.ShipRuntime.SetFaction(2);
            await CheckCrosshairs(400);
            Capture(viewport, "selected-enemy", new Rect2I((Vector2I)center - new Vector2I(55, 120), new Vector2I(560, 190)));
            hostile.Teleport(position + new Vector2(100, -78), 0, Vector2.Zero);
            hostile.ShipPresentation.Snap();
            await CheckCrosshairs(playerRange * .30f);
            Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(ship.ShipRuntime.AuthoritativeTick), Is.True);
            await CheckCrosshairs(playerRange * .30f, false);
            viewport.CanvasTransform = projection;

            var bounds = world.Universe!.Bounds;
            ship.Teleport(bounds * .5f, 0, Vector2.Zero);
            var map = new UniverseMapPlot { Size = viewport.Size };
            hud.AddChild(map);
            map.Bind(world);
            map.BindSensors(sensors);
            using var wheel = new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Factor = 32, Pressed = true, Position = center };
            map._GuiInput(wheel);
            await DrawFrame(tree);
            Capture(viewport, "map-range");
            using var active = viewport.GetTexture().GetImage();
            ship.ShipRuntime.SetCondition(new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", ""), true);
            map.QueueRedraw();
            await DrawFrame(tree);
            using var offline = viewport.GetTexture().GetImage();
            var overview = new UniverseMapProjection(new Rect2(Vector2.Zero, bounds), map.Size, 18);
            var radius = (float)sensors.Range * overview.Scale * 32;
            var changed = 0;
            for (var y = (int)center.Y - 10; y <= center.Y + 10; y++)
            for (var x = (int)center.X - (int)radius - 10; x < center.X; x++)
            {
                if (active.GetPixel(x, y) == offline.GetPixel(x, y)) continue;
                var distance = center.DistanceTo(new Vector2(x + .5f, y + .5f));
                Assert.That(distance, Is.EqualTo(radius).Within(3));
                changed++;
            }
            Assert.That(changed, Is.GreaterThan(15), "Missing radar boundary on the zoomed map.");

            async Task CheckCrosshairs(float depth, bool visible = true)
            {
                await DrawFrame(tree);
                using var image = viewport.GetTexture().GetImage();
                foreach (var muzzle in ship.ShipRuntime.WeaponFixturePoints)
                {
                    var point = (Vector2I)(center + new Vector2(depth, muzzle.Y) * flightZoom).Round();
                    var green = 0;
                    for (var y = point.Y - 6; y <= point.Y + 6; y++)
                    for (var x = point.X - 6; x <= point.X + 6; x++)
                        if (image.GetPixel(x, y) is { A: > .5f, G: > .6f, R: < .2f, B: < .2f }) green++;
                    Assert.That(green > 10, Is.EqualTo(visible), $"Weapon crosshair at {point}");
                }
            }

            async Task CheckFlight(bool weapons, bool radar, (string Mode, bool Ship, bool Station) enemyWeapons,
                (string Mode, bool Visible) enemyEngagement, (string Mode, bool Visible) enemyRetreat)
            {
                using var settings = new Godot.Collections.Dictionary { ["weapons"] = weapons, ["radar"] = radar };
                config.SetValue("ranges", "player", settings);
                config.SetValue("ranges", "enemy_weapons", enemyWeapons.Mode);
                config.SetValue("ranges", "enemy_engagement", enemyEngagement.Mode);
                config.SetValue("ranges", "enemy_retreat", enemyRetreat.Mode);
                RangeSettings.Load(config);
                await DrawFrame(tree);
                using var image = viewport.GetTexture().GetImage();
                var enemy = hostile.Definition.Enemy!;
                Assert.That(HasArc(position, playerRange), Is.EqualTo(weapons), "Player weapon");
                Assert.That(HasArc(position, (float)sensors.Range), Is.EqualTo(radar), "Player radar");
                Assert.That(HasArc(hostile.DisplayedPosition, (float)enemy.Weapon.Range),
                    Is.EqualTo(enemyWeapons.Ship), "Hostile ship");
                Assert.That(HasArc(hostile.DisplayedPosition, enemy.EngagementRange),
                    Is.EqualTo(enemyEngagement.Visible), "Hostile engagement");
                Assert.That(HasArc(hostile.DisplayedPosition, enemy.RetreatRange),
                    Is.EqualTo(enemyRetreat.Visible), "Hostile retreat");
                Assert.That(HasArc(station.Position, (float)station.Definition.Turrets[0].Range),
                    Is.EqualTo(enemyWeapons.Station), "Hostile station");

                bool HasArc(Vector2 origin, float range)
                {
                    var top = (Vector2I)(projection * (origin + Vector2.Up * range)).Round();
                    Assert.That(top.Y, Is.GreaterThanOrEqualTo(8), "Range sample outside the viewport.");
                    var pixels = 0;
                    for (var x = top.X - 24; x <= top.X + 24; x++)
                    for (var y = top.Y - 8; y <= top.Y + 8; y++)
                        if (image.GetPixel(x, y).A > .1f) pixels++;
                    return pixels > 30;
                }
            }
        }
        finally
        {
            config.SetValue("ranges", "player", player);
            config.SetValue("ranges", "enemy_weapons", enemies);
            config.SetValue("ranges", "enemy_engagement", engagement);
            config.SetValue("ranges", "enemy_retreat", retreat);
            RangeSettings.Load(config);
            viewport.Free();
        }
    }

    private static void AssertBracketRanks(SubViewport viewport, ShipController[] fighters)
    {
        using var image = viewport.GetTexture().GetImage();
        var corners = new Vector2[4];
        foreach (var fighter in fighters)
        {
            var sprite = fighter.ShipPresentation.Sprite;
            TargetIndicatorGeometry.ProjectBounds(sprite.GetRect().Grow(4), sprite.GlobalTransform, corners);
            for (var edge = 0; edge < corners.Length; edge++)
            {
                var middle = (Vector2I)corners[edge].Lerp(corners[(edge + 1) % 4], .5f).Round();
                var red = false;
                for (var y = middle.Y - 2; y <= middle.Y + 2; y++)
                for (var x = middle.X - 2; x <= middle.X + 2; x++)
                    red |= image.GetPixel(x, y) is { A: > .7f, R: > .8f, G: < .4f, B: < .4f };
                Assert.That(red, Is.EqualTo(fighter == fighters[^1]), $"Hostile border at {middle}");
            }
            var whitePixels = 0;
            var center = (Vector2I)fighter.DisplayedPosition;
            for (var y = center.Y + 38; y < center.Y + 58; y++)
                for (var x = center.X - 36; x < center.X - 16; x++)
                    if (image.GetPixel(x, y) is { A: > .5f, R: > .6f, G: > .6f, B: > .6f }) whitePixels++;
            if (fighter.Definition.Enemy!.Tier == 1) Assert.That(whitePixels, Is.Zero);
            else Assert.That(whitePixels, Is.GreaterThan(10), fighter.Definition.Id);
        }
    }

    private static async Task VerifyShipScanner(SceneTree tree, SubViewport viewport, UiCanvas canvas,
        GameWorld world, ShipController observer)
    {
        var scanner = canvas.GetNode<ScannerControl>("%PlayerHud/ScannerAnchor/ScannerControl");
        var target = world.SpawnEntity(new EntitySpawnRecord("00000000000000000000000000000002", "fighter",
            observer.GlobalPosition + new Vector2(200, 0), 0, Vector2.Zero));
        using var sensors = new ShipSensorController(world);
        var source = new ScanSource();
        sensors.Bind(observer);
        scanner.Bind(sensors, source);
        sensors.SelectAt(target.DisplayedPosition);
        Assert.That(sensors.ScanTarget, Is.SameAs(target));
        await DrawFrame(tree);
        Assert.That(scanner.Visible, Is.False);
        var summary = new ScannerSummaryService().GetSummary(target);
        source.ScannerSummary = summary;
        await DrawFrame(tree);
        Assert.That(scanner.IsVisibleInTree(), Is.True);
        Assert.That(scanner.GetNode<ProgressBar>("EnemyEnergyBar").Visible, Is.False);
        Capture(viewport, "scanner");
        source.ScannerSummary = null;
        await DrawFrame(tree);
        Assert.That(scanner.Visible, Is.False);
        source.ScannerSummary = summary;
        await DrawFrame(tree);
        Assert.That(scanner.IsVisibleInTree(), Is.True);
        observer.ShipRuntime.SetCondition(new Scripts.ConditionSystem.ConditionDefinition("disrupted", "Disrupted", ""), true);
        Assert.That(scanner.Visible, Is.False);
        Assert.That(scanner.IsProcessing(), Is.False);
    }

    private static void AssertShipLayout(InventoryMenu menu, Control area)
    {
        var panel = menu.GetNode<PanelContainer>("CenterContainer/MenuPanel");
        var equipment = menu.GetNode<PanelContainer>("%EquipmentSection");
        var inventory = menu.GetNode<PanelContainer>("%PlayerInventory");
        Assert.That(panel.GetGlobalRect(), Is.EqualTo(area.GetGlobalRect()));
        Assert.That(equipment.Size.X, Is.EqualTo(inventory.Size.X * 2).Within(2));
        Assert.That(equipment.Size.Y, Is.EqualTo(inventory.Size.Y));
        Assert.That(panel.GetGlobalRect().Encloses(equipment.GetGlobalRect()), Is.True);
        Assert.That(panel.GetGlobalRect().Encloses(inventory.GetGlobalRect()), Is.True);
        var frame = (StyleBoxFlat)panel.GetThemeStylebox("panel");
        var section = (StyleBoxFlat)equipment.GetThemeStylebox("panel");
        Assert.That(frame.BgColor.A, Is.EqualTo(1));
        Assert.That(frame.BorderWidthLeft, Is.GreaterThan(section.BorderWidthLeft));
        Assert.That(section.BorderWidthLeft, Is.EqualTo(1));
        Assert.That(inventory.GetThemeStylebox("panel"), Is.SameAs(section));
    }

    internal static void AddPreviewBackground(SubViewport viewport)
    {
        if (!string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("SMPGWM_STATION_UI_CAPTURE")))
            viewport.AddChild(new ParallaxMotion());
    }

    private static async Task VerifyActiveEffects(SceneTree tree, SubViewport viewport, PlayerStatsPanel stats,
        ShipRuntime ship, Rect2 menu)
    {
        var idleSize = stats.Size;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        ship.InitializeResources();
        foreach (var id in new[] { "miningEfficiencyBoost", "infection", "infection", "energyProductionSurge",
                     "delayedExplosion", "energyProductionPenalty" })
        {
            Assert.That(data.AbilityDefinitions.TryGetBehaviour(id, out var behaviour), Is.True);
            Assert.That(ship.ApplyBehaviour(behaviour, 0, abilities.NextIdentity(), out _), Is.True);
        }
        abilities.ApplySourceBehaviour(ship, "sunExposure", BehaviourSource.Area(1), 0);
        ship.Expire(24);
        await DrawFrame(tree);
        var grid = stats.GetNode<GridContainer>("%ActiveEffects");
        Capture(viewport, "active-effects", (Rect2I)stats.GetGlobalRect());
        Assert.That(grid.IsVisibleInTree(), Is.True);
        Assert.That(stats.Size.X, Is.EqualTo(idleSize.X));
        Assert.That(grid.GetChildCount(), Is.EqualTo(6));
        Assert.That(grid.GetChild<Control>(5).Position.Y, Is.GreaterThan(grid.GetChild<Control>(0).Position.Y));
        foreach (Control cell in grid.GetChildren())
        {
            var label = cell.GetNode<Label>("Value");
            Assert.That(label.GetGlobalRect().Position.Y, Is.GreaterThanOrEqualTo(cell.GetNode<Control>("Icon").GetGlobalRect().End.Y));
            Assert.That(stats.GetGlobalRect().Encloses(cell.GetGlobalRect()), Is.True);
            Assert.That(menu.Intersects(cell.GetGlobalRect()), Is.False);
        }
        abilities.RemoveSourceBehaviour(ship, "sunExposure", BehaviourSource.Area(1));
        ship.Expire(600);
        await DrawFrame(tree);
        Assert.That(stats.Size, Is.EqualTo(idleSize));
    }

    private static async Task DrawFrame(SceneTree tree)
    {
        for (var frame = 0; frame < 3; frame++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static void AssertPixels(SubViewport viewport, Rect2 rect)
    {
        using var image = viewport.GetTexture().GetImage();
        var visible = 0;
        for (var y = (int)rect.Position.Y; y < (int)rect.End.Y; y += 4)
            for (var x = (int)rect.Position.X; x < (int)rect.End.X; x += 4)
                if (image.GetPixel(x, y).A > .1f) visible++;
        Assert.That(visible, Is.GreaterThan(100), "The station UI must produce visible pixels.");
    }

    private static void AssertGridPixels(SubViewport viewport, Rect2 rect)
    {
        Assert.That(rect.Size.X, Is.GreaterThan(250));
        Assert.That(rect.Size.Y, Is.GreaterThan(150));
        using var image = viewport.GetTexture().GetImage();
        var foreground = 0;
        for (var y = (int)rect.Position.Y; y < (int)rect.End.Y; y += 2)
            for (var x = (int)rect.Position.X; x < (int)rect.End.X; x += 2)
            {
                var pixel = image.GetPixel(x, y);
                if (pixel.A > .1f && Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) > .4f) foreground++;
            }
        Assert.That(foreground, Is.GreaterThan(20), "Each inventory grid must render its item icons inside the capture.");
    }

    internal static void Capture(SubViewport viewport, string name, Rect2I? region = null)
    {
        var directory = System.Environment.GetEnvironmentVariable("SMPGWM_STATION_UI_CAPTURE");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        using var image = viewport.GetTexture().GetImage();
        using var section = region.HasValue ? image.GetRegion(region.Value) : null;
        Assert.That((section ?? image).SavePng(Path.Combine(directory, name + ".png")), Is.EqualTo(Error.Ok));
    }
}
