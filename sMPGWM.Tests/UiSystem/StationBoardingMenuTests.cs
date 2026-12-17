using System.Reflection;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationBoardingMenuTests
{
    [Test]
    public void VendorUsesRealStackLimitedSlotsAndSharedSearchSortAndTooltips()
    {
        using var fixture = new TradingMenuFixture();
        long quantity = 0;
        var stacks = 0;
        foreach (var cell in fixture.Vendor.Cells)
        {
            Assert.That(cell.Binding, Is.TypeOf<ItemCellBinding>());
            if (cell.Binding is not ItemCellBinding { Entity: { } item } || item.DefinitionId != fixture.Resource.Id) continue;
            stacks++;
            quantity += item.Count;
            Assert.That(item.Count, Is.InRange(1, fixture.Resource.StackLimit));
            Assert.That(cell.TooltipText, Does.Contain("Buy").And.Contain("Sell"));
        }
        Assert.That(quantity, Is.EqualTo(fixture.Trader.RestockTarget));
        Assert.That(stacks, Is.EqualTo((quantity + fixture.Resource.StackLimit - 1) / fixture.Resource.StackLimit));
        Assert.That(fixture.Vendor.GetNode<OptionButton>("FilterToolbar/SortSelector").IsItemDisabled(2), Is.False);
        Search(fixture.Vendor, fixture.Resource.DisplayName);
        foreach (var cell in fixture.Vendor.Cells)
            if (cell.Binding is ItemCellBinding { Entity: { } item }) Assert.That(item.DefinitionId, Is.EqualTo(fixture.Resource.Id));
        Assert.That(fixture.Menu.FindChild("QuantityRow", true, false), Is.Null);
    }

    [Test]
    public void ControlClickBuysAndSellsEntireSourceStackOnlyAfterHostSimulation()
    {
        using var fixture = new TradingMenuFixture();
        var buyCount = ((ItemCellBinding)fixture.Offer.Binding!).Entity!.Count;
        var balance = fixture.Account.Balance;
        var stock = fixture.Trader.Stock[fixture.ResourceSlot];
        var buyPrice = ResourcePricing.PurchaseUnitPrice(fixture.Resource, GameplayDefinitions.Current.TradingPolicy);
        var sellPrice = ResourcePricing.SaleUnitPrice(fixture.Resource, GameplayDefinitions.Current.TradingPolicy);
        Click(fixture.Offer, control: true);
        Assert.That(fixture.Network.TradePending, Is.True);
        Assert.That(fixture.Account.Balance, Is.EqualTo(balance));
        fixture.Step();
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + buyCount));
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(stock - buyCount));
        var source = ((ItemCellBinding)fixture.CargoCell.Binding!).Entity!;
        Click(fixture.CargoCell, control: true);
        fixture.Step();
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + buyCount - source.Count));
        Assert.That(fixture.Account.Balance, Is.EqualTo(balance - buyCount * buyPrice + source.Count * sellPrice));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void SellingAStackAboveTargetLeavesOtherCargoStacksUntouched()
    {
        using var fixture = new TradingMenuFixture();
        var inventory = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, fixture.Resource.Id, fixture.Resource.StackLimit + 3), Is.EqualTo(InventoryResult.Success));
        var source = ((ItemCellBinding)fixture.CargoCell.Binding!).Entity!;
        var other = new Dictionary<ItemEntityId, int>();
        foreach (var entry in inventory.InventorySnapshot.Occupied)
            if (entry.Entity.Id != source.Id) other.Add(entry.Entity.Id, entry.Entity.Count);
        Click(fixture.CargoCell, control: true);
        fixture.Step();
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(fixture.Trader.RestockTarget + source.Count));
        foreach (var entry in inventory.InventorySnapshot.Occupied)
        {
            Assert.That(entry.Entity.Id, Is.Not.EqualTo(source.Id));
            Assert.That(entry.Entity.Count, Is.EqualTo(other[entry.Entity.Id]));
            other.Remove(entry.Entity.Id);
        }
        Assert.That(other, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ShiftRightSplitsHalfIntoAnEmptySlotOnEitherSideWithoutCurrency(bool vendor)
    {
        using var fixture = new TradingMenuFixture();
        if (!vendor)
        {
            var inventory = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
            inventory.ItemStore.CreateItems(inventory.ItemContainer, fixture.Resource.Id, 7);
        }
        var cell = vendor ? fixture.Offer : fixture.CargoCell;
        var source = ((ItemCellBinding)cell.Binding!).Entity!;
        var quantity = source.Count / 2;
        var account = fixture.Account.Balance;
        var traderBalance = fixture.Trader.Account.Balance;
        var target = Empty(vendor ? fixture.Vendor : fixture.Cargo, 4);
        Click(cell, shift: true, right: true);
        Click(target);
        fixture.Step();
        var inventorySnapshot = vendor ? fixture.Trader.Inventory.InventorySnapshot : fixture.Context.GameWorld.LocalParticipant!.InventoryController!.InventorySnapshot;
        var foundSource = false;
        var foundSplit = false;
        foreach (var entry in inventorySnapshot.Occupied)
        {
            if (entry.Entity.Id == source.Id) { Assert.That(entry.Entity.Count, Is.EqualTo(source.Count - quantity)); foundSource = true; }
            else if (entry.Entity.DefinitionId == source.DefinitionId && entry.Entity.Count == quantity) foundSplit = true;
        }
        Assert.That(foundSource && foundSplit, Is.True);
        Assert.That(((ItemCellBinding)target.Binding!).Entity?.Count, Is.EqualTo(quantity), "The split must stay in the selected visual slot.");
        Assert.That(fixture.Account.Balance, Is.EqualTo(account));
        Assert.That(fixture.Trader.Account.Balance, Is.EqualTo(traderBalance));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CrossInventoryDropPreservesChosenEmptyVisualSlot(bool purchase)
    {
        using var fixture = new TradingMenuFixture();
        if (!purchase)
        {
            var cargo = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
            cargo.ItemStore.CreateItems(cargo.ItemContainer, fixture.Resource.Id, 7);
        }
        var source = purchase ? fixture.Offer : fixture.CargoCell;
        var item = ((ItemCellBinding)source.Binding!).Entity!;
        var target = Empty(purchase ? fixture.Cargo : fixture.Vendor, 4);
        Click(source);
        Click(target);
        fixture.Step();
        Assert.That(((ItemCellBinding)target.Binding!).Entity?.Id, Is.EqualTo(item.Id));
        Assert.That(((ItemCellBinding)target.Binding!).Entity?.Count, Is.EqualTo(item.Count));
    }

    [Test]
    public void SplitDialogDefaultsToHalfAndOneItemCanBeBoughtByPickingOne()
    {
        using var fixture = new TradingMenuFixture();
        var count = ((ItemCellBinding)fixture.Offer.Binding!).Entity!.Count;
        Click(fixture.Offer, shift: true);
        var dialog = fixture.Menu.Trading.GetNode<StackSplitDialog>("StackSplitDialog");
        Assert.That(dialog.Visible, Is.True);
        var slider = (HSlider)dialog.FindChild("QuantitySlider", true, false);
        var amount = (SpinBox)dialog.FindChild("Quantity", true, false);
        Assert.That(slider.Value, Is.EqualTo(count / 2));
        Assert.That(slider.MaxValue, Is.EqualTo(count - 1));
        amount.Value = 1;
        dialog.EmitSignal(StackSplitDialog.SignalName.Confirmed);
        Click(Empty(fixture.Cargo));
        fixture.Step();
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + 1));
    }

    [Test]
    public void CancelledOrStaleSplitDialogCannotTrade()
    {
        using var fixture = new TradingMenuFixture();
        var stock = fixture.Trader.Stock[fixture.ResourceSlot];
        Click(fixture.Offer, shift: true);
        var dialog = fixture.Menu.Trading.GetNode<StackSplitDialog>("StackSplitDialog");
        dialog.EmitSignal(StackSplitDialog.SignalName.Canceled);
        Click(Empty(fixture.Cargo));
        Assert.That(fixture.Network.TradePending, Is.False);
        Click(fixture.Offer, shift: true);
        fixture.Network.OpenTrading(fixture.Trader.StationId);
        Assert.That(dialog.Visible, Is.False);
        dialog.EmitSignal(StackSplitDialog.SignalName.Confirmed);
        Click(Empty(fixture.Cargo));
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(stock));
    }

    [Test]
    public void TradeCursorDistinguishesTheSourceCargoAndOutsideTheGrids()
    {
        using var fixture = new TradingMenuFixture();
        var pointer = fixture.Menu.Trading.GetNode<ItemPointerOverlay>("TradePointer");
        Click(fixture.Offer);
        pointer.UpdateTarget(fixture.Offer);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        pointer.UpdateTarget(Empty(fixture.Cargo));
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        pointer.UpdateTarget(null);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        fixture.Menu.Unbind();
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
    }

    [Test]
    public void NativeDragTransfersTheWholeStackAndViewChangesInvalidateIt()
    {
        using var fixture = new TradingMenuFixture();
        var offer = fixture.Offer;
        var quantity = ((ItemCellBinding)offer.Binding!).Entity!.Count;
        Click(offer);
        using var drag = offer._GetDragData(Vector2.Zero);
        var target = Empty(fixture.Cargo);
        Assert.That(target._CanDropData(Vector2.Zero, drag), Is.True);
        target._DropData(Vector2.Zero, drag);
        fixture.Step();
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + quantity));
        Click(fixture.Offer);
        using var stale = fixture.Offer._GetDragData(Vector2.Zero);
        Search(fixture.Vendor, fixture.Resource.DisplayName);
        Assert.That(fixture.Cargo._CanDropData(Vector2.Zero, stale), Is.False);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void ClosingReleasesCellHandlersAndInvalidatesOutstandingDrag()
    {
        using var fixture = new TradingMenuFixture();
        var offer = fixture.Offer;
        Click(offer);
        using var drag = offer._GetDragData(Vector2.Zero);
        var target = Empty(fixture.Cargo);
        fixture.Menu.Unbind();
        Assert.That(offer.DragRequested, Is.Null);
        Assert.That(offer.DropRequested, Is.Null);
        Assert.That(target.DropValidated, Is.Null);
        Assert.That(target._CanDropData(Vector2.Zero, drag), Is.False);
        Click(offer, control: true);
        Assert.That(fixture.Network.TradePending, Is.False);
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void ClosingRetainedBoardingDismissesPanePopup(bool vendor, bool weapons)
    {
        using var fixture = new TradingMenuFixture();
        var pane = vendor ? fixture.Vendor : fixture.Cargo;
        var popup = weapons ? pane.GetNode<MenuButton>("FilterToolbar/WeaponFilter").GetPopup()
            : pane.GetNode<OptionButton>("FilterToolbar/SortSelector").GetPopup();
        popup.Popup();
        Assert.That(popup.Visible, Is.True);
        fixture.Menu.Unbind();
        Assert.That(popup.Visible, Is.False);
    }

    [Test]
    public void ClosingRetainedBoardingDismissesHoveredTooltipAndReopeningRestoresIt()
    {
        using var fixture = new TradingMenuFixture();
        var cell = fixture.Offer;
        var tooltipText = cell.TooltipText;
        cell._Notification((int)Control.NotificationMouseEnter);
        Assert.That(cell.TooltipText, Is.Not.Empty);
        fixture.Menu.Unbind();
        Assert.That(cell.TooltipText, Is.Empty);
        var inventory = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
        fixture.Menu.Bind(inventory, "Retained trader", fixture.Network, fixture.Trader.StationId);
        Assert.That(fixture.Offer, Is.SameAs(cell));
        cell._Notification((int)Control.NotificationMouseEnter);
        Assert.That(cell.TooltipText, Is.EqualTo(tooltipText));
    }

    [Test]
    public void PreparedFilteredVendorCanRefreshAndLoseItsBaseline()
    {
        using var fixture = new TradingMenuFixture();
        var inventory = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
        fixture.Menu.PrepareAsync(inventory, () => Task.CompletedTask).GetAwaiter().GetResult();
        fixture.Menu.Bind(inventory, "Prepared trader", fixture.Network, fixture.Trader.StationId);
        Search(fixture.Vendor, "No matching resource");
        var refresh = typeof(StationTradingMenu).GetMethod("RefreshTrading", BindingFlags.Instance | BindingFlags.NonPublic)!;
        refresh.Invoke(fixture.Menu.Trading, null);
        typeof(NetworkManager).GetProperty("CurrentTrader")!.SetValue(fixture.Network, null);
        refresh.Invoke(fixture.Menu.Trading, null);
        fixture.Menu.Unbind();
        foreach (var cell in fixture.Vendor.Cells) Assert.That(cell.DragRequested, Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void PreparedSearchRetainsFocusCaretAndSelectionAcrossTypingAndTraderRefresh(bool vendor)
    {
        using var fixture = new TradingMenuFixture();
        var inventory = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
        fixture.Menu.PrepareAsync(inventory, () => Task.CompletedTask).GetAwaiter().GetResult();
        fixture.Menu.Bind(inventory, "Prepared trader", fixture.Network, fixture.Trader.StationId);
        var pane = vendor ? fixture.Vendor : fixture.Cargo;
        var search = pane.GetNode<LineEdit>("FilterToolbar/LineEdit");
        search.GrabFocus();
        Assert.That(search.HasFocus(), Is.True);
        var focusLosses = 0;
        search.FocusExited += () => focusLosses++;

        foreach (var text in new[] { "No matching resource", "No matching resources", "No matching resources!" })
        {
            search.Text = text;
            search.CaretColumn = text.Length;
            search.EmitSignal(LineEdit.SignalName.TextChanged, text);
            Assert.That(search.HasFocus(), Is.True, "Filtering must allow the next character without clicking again.");
            Assert.That(search.CaretColumn, Is.EqualTo(text.Length));
            Assert.That(search.Text, Is.EqualTo(text));
        }

        search.CaretColumn = 7;
        search.Select(3, 7);
        var baseline = fixture.Network.CurrentTrader!;
        var definitions = new int[baseline.Definitions.Count];
        for (var index = 0; index < definitions.Length; index++) definitions[index] = baseline.Definitions[index];
        var slots = new ItemEntity?[baseline.InventorySnapshot.Capacity];
        for (var index = 0; index < slots.Length; index++) slots[index] = baseline.InventorySnapshot.Slots[index];
        var changed = baseline.InventorySnapshot.Occupied[0];
        slots[changed.Address] = changed.Entity.Count == 1 ? null :
            new ItemEntity(changed.Entity.Id, changed.Entity.ItemDefinition, changed.Entity.Count - 1);
        SetView(fixture.Network, fixture.Menu, new TraderView(baseline.Station, baseline.Token, baseline.Balance,
            baseline.RestockTarget, definitions, new InventorySnapshot(baseline.Revision + 1, slots)));

        Assert.That(search.HasFocus(), Is.True);
        Assert.That(search.Text, Is.EqualTo("No matching resources!"));
        Assert.That(search.CaretColumn, Is.EqualTo(7));
        Assert.That(search.GetSelectedText(), Is.EqualTo("matc"));
        Assert.That(focusLosses, Is.Zero, "Refreshing must preserve focus continuously rather than reclaiming it afterward.");
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void EquivalentTraderRefreshPreservesCarriedStackAndSplitDialog()
    {
        using var fixture = new TradingMenuFixture();
        var baseline = fixture.Network.CurrentTrader!;
        var definitions = new int[baseline.Definitions.Count];
        for (var index = 0; index < definitions.Length; index++) definitions[index] = baseline.Definitions[index];
        var slots = new ItemEntity?[baseline.InventorySnapshot.Capacity];
        for (var index = 0; index < slots.Length; index++) slots[index] = baseline.InventorySnapshot.Slots[index];
        TraderView Equivalent() => new(baseline.Station, baseline.Token, baseline.Balance, baseline.RestockTarget,
            definitions, new InventorySnapshot(baseline.Revision, slots));
        Click(fixture.Offer);
        using var drag = fixture.Offer._GetDragData(Vector2.Zero);
        SetView(fixture.Network, fixture.Menu, Equivalent());
        Assert.That(Empty(fixture.Cargo)._CanDropData(Vector2.Zero, drag), Is.True);
        fixture.Menu.Trading._Notification((int)Control.NotificationDragEnd);
        Click(fixture.Offer, shift: true);
        var dialog = fixture.Menu.Trading.GetNode<StackSplitDialog>("StackSplitDialog");
        SetView(fixture.Network, fixture.Menu, Equivalent());
        Assert.That(dialog.Visible, Is.True);
        dialog.EmitSignal(StackSplitDialog.SignalName.Confirmed);
        Click(Empty(fixture.Cargo));
        Assert.That(fixture.Network.TradePending, Is.True);
    }

    [Test]
    public void ChangedCatalogueRefreshesCargoTooltipWithoutChangingCargoRevision()
    {
        using var fixture = new TradingMenuFixture();
        var cargo = fixture.Context.GameWorld.LocalParticipant!.InventoryController!;
        cargo.ItemStore.CreateItems(cargo.ItemContainer, fixture.Resource.Id, 1);
        var revision = cargo.InventorySnapshot.Revision;
        Assert.That(fixture.CargoCell.TooltipText, Does.Contain("Sell:"));
        var baseline = fixture.Network.CurrentTrader!;
        SetView(fixture.Network, fixture.Menu, new TraderView(baseline.Station, baseline.Token, baseline.Balance,
            baseline.RestockTarget, Array.Empty<int>(), baseline.InventorySnapshot));
        Assert.That(cargo.InventorySnapshot.Revision, Is.EqualTo(revision));
        Assert.That(fixture.CargoCell.TooltipText, Does.Contain("does not buy").And.Not.Contain("Sell:"));
    }

    internal static ClickableIcon Empty(InventoryContainer inventory, int skip = 0)
    {
        foreach (var cell in inventory.Cells)
            if (cell.Binding is ItemCellBinding { Entity: null } && skip-- == 0) return cell;
        throw new AssertionException("Missing empty inventory slot.");
    }

    private static StationBoardingMenu CreateMenu(Node? parent = null)
    {
        var menu = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn").Instantiate<StationBoardingMenu>();
        (parent ?? ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests")).AddChild(menu);
        return menu;
    }

    private static int DefinitionIndex(string id)
    {
        var definitions = GameplayDefinitions.Current.Items.All;
        for (var index = 0; index < definitions.Count; index++) if (definitions[index].Id == id) return index;
        throw new AssertionException("Missing definition " + id);
    }

    private static ClickableIcon FindOffer(InventoryContainer vendor, int definition)
    {
        foreach (var cell in vendor.Cells)
            if (cell.Binding is ItemCellBinding { Entity: { } item } && item.DefinitionId == GameplayDefinitions.Current.Items.All[definition].Id) return cell;
        throw new AssertionException("Missing vendor cell.");
    }

    private static int FindTab(TabBar tabs, string id)
    {
        for (var index = 1; index < tabs.TabCount; index++) if (tabs.GetTabMetadata(index).AsString() == id) return index;
        throw new AssertionException("Missing category tab " + id);
    }

    private static void Search(InventoryContainer view, string value)
    {
        var search = view.GetNode<LineEdit>("FilterToolbar/LineEdit");
        search.Text = value;
        search.EmitSignal(LineEdit.SignalName.TextChanged, value);
    }

    private static void Click(ClickableIcon cell, bool control = false, bool shift = false, bool right = false)
    {
        using var pressed = new InputEventMouseButton { ButtonIndex = right ? MouseButton.Right : MouseButton.Left, Pressed = true, CtrlPressed = control, ShiftPressed = shift };
        cell._GuiInput(pressed);
    }

    private static void SetView(NetworkManager network, StationBoardingMenu menu, TraderView view)
    {
        typeof(NetworkManager).GetProperty("CurrentTrader")!.SetValue(network, view);
        typeof(StationTradingMenu).GetMethod("RefreshTrading", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(menu.Trading, null);
    }

    internal sealed class TradingMenuFixture : IDisposable
    {
        internal readonly TestSessionContext Context = new();
        internal StationBoardingMenu Menu { get; }
        internal NetworkManager Network => Context.GameSession.NetworkManager;
        internal CurrencyAccount Account => Context.GameWorld.LocalParticipant!.Account!;
        internal TraderState Trader { get; }
        internal int ResourceSlot { get; }
        internal ResourceItemDefinition Resource { get; }
        internal int ResourceIndex => Trader.Catalogue[ResourceSlot];
        internal InventoryContainer Vendor => Menu.Trading.GetNode<InventoryContainer>("%Inventories/StationInventory/InventoryContainer");
        internal InventoryContainer Cargo => Menu.Trading.GetNode<InventoryContainer>("%Inventories/PlayerInventory/InventoryContainer");
        internal ClickableIcon Offer => FindOffer(Vendor, ResourceIndex);
        internal ClickableIcon CargoCell
        {
            get
            {
                foreach (var cell in Cargo.Cells)
                    if (cell.Binding is ItemCellBinding { Entity: { } entity } && entity.DefinitionId == Resource.Id) return cell;
                throw new AssertionException("Missing cargo resource.");
            }
        }
        internal long CargoQuantity
        {
            get
            {
                long count = 0;
                foreach (var entity in Context.GameWorld.LocalParticipant!.InventoryController!.InventorySnapshot.Slots)
                    if (entity?.DefinitionId == Resource.Id) count += entity.Count;
                return count;
            }
        }
        internal long InitialCargo { get; }
        private long _tick;

        internal TradingMenuFixture(Node? menuParent = null)
        {
            var world = Context.GameWorld;
            world.EnrollPlayer(1, "test:trading-grid");
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.LocalParticipant!.ControlledShip!;
            var station = world.SpaceStations[0];
            foreach (var candidate in world.SpaceStations)
                if (world.Traders.TryGetValue(candidate.Id, out var trader) && trader.Catalogue.Count > 0) { station = candidate; break; }
            Trader = world.Traders[station.Id];
            Assert.That(Trader.Catalogue.Count, Is.GreaterThan(0));
            ResourceSlot = 0;
            Resource = (ResourceItemDefinition)GameplayDefinitions.Current.Items.All[ResourceIndex];
            InitialCargo = CargoQuantity;
            ship.GlobalPosition = station.Position;
            Assert.That(Network.RequestStationPermission(station.Id), Is.True);
            ship.GlobalPosition = station.GetHubPosition(ship.Docking.HubIndex);
            Assert.That(Network.RequestStationLanding(), Is.True);
            _tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
            world.StepStationDocking(new(_tick));
            Menu = CreateMenu(menuParent);
            Menu.Bind(ship.InventoryController, station.Definition.DisplayName, Network, station.Id);
            Assert.That(Network.CurrentTrader, Is.Not.Null);
        }

        internal void Step() => Network.GameplaySimulation.Step(++_tick, _ => true, (_, _, _) => { });
        public void Dispose() { Menu.Free(); Context.Dispose(); }
    }
}
