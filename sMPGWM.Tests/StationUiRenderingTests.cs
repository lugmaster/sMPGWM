using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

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
            viewport.AddChild(hud);
            tree.Root.GetNode("Tests").AddChild(viewport);
            hud.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var stats = hud.GetNode<PlayerStatsPanel>("StatsAnchor/PlayerStatsPanel");
            stats.Bind(network);
            var communications = hud.GetNode<StationCommunications>("RadarAnchor/StationCommunications");
            communications.Open(1, "Trading Station");
            communications.SetAnswer("Granted");
            await DrawFrame(tree);
            var bounds = new Rect2(Vector2.Zero, viewport.Size);
            var commsRect = communications.GetGlobalRect();
            var radarRect = hud.GetNode<Control>("RadarAnchor/RadarControl").GetGlobalRect();
            Assert.That(bounds.Encloses(commsRect), Is.True, "Communications must fit inside the viewport.");
            Assert.That(commsRect.End.Y, Is.LessThanOrEqualTo(radarRect.Position.Y), "Communications must sit above the radar.");
            AssertPixels(viewport, commsRect);
            Capture(viewport, "communications");
            communications.Close();
            await VerifyActiveEffects(tree, viewport, stats, world.LocalParticipant.ControlledShip.ShipRuntime);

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
        }
        finally { viewport.Free(); network.Free(); world.Free(); }
        await UiSystem.TradingGestureInputTests.Verify(tree);
    }

    private static async Task VerifyActiveEffects(SceneTree tree, SubViewport viewport, PlayerStatsPanel stats, ShipRuntime ship)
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

    private static void Capture(SubViewport viewport, string name, Rect2I? region = null)
    {
        var directory = System.Environment.GetEnvironmentVariable("SMPGWM_STATION_UI_CAPTURE");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        using var image = viewport.GetTexture().GetImage();
        using var section = region.HasValue ? image.GetRegion(region.Value) : null;
        (section ?? image).SavePng(Path.Combine(directory, name + ".png"));
    }
}
