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
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationBoardingMenuTests
{
    [Test]
    public void VendorReusesInventoryTabsSearchFiltersAndSortWithSoldOutPricesInTooltips()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var world = new GameWorld();
        root.AddChild(world);
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, new("fighter"));
        world.LocalParticipant!.Account = new CurrencyAccount(1, 1000);
        var network = new NetworkManager { GameWorld = world };
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "iron_ore", 30);
        var menu = CreateMenu();
        try
        {
            menu.Bind(inventory, "Trading Station", network, 1);
            var iron = DefinitionIndex("iron_ore");
            var graphite = DefinitionIndex("graphite_raw");
            var indices = new[] { iron, graphite };
            System.Array.Sort(indices);
            var stock = new long[2];
            for (var index = 0; index < 2; index++) stock[index] = indices[index] == iron ? 0 : 100;
            SetView(network, menu, new TraderView(1, 1, 0, 5000, 100, indices, stock));
            var vendor = menu.GetNode<InventoryContainer>("%StationInventory/InventoryContainer");
            var cargo = menu.GetNode<InventoryContainer>("%PlayerInventory/InventoryContainer");
            Assert.That(vendor.Cells.Count, Is.EqualTo(2));
            foreach (var cell in vendor.Cells) Assert.That(cell.Binding, Is.TypeOf<VendorOfferBinding>());
            var offer = FindOffer(vendor, iron);
            Assert.That(((VendorOfferBinding)offer.Binding!).Quantity, Is.Zero);
            Assert.That(offer.TooltipText, Does.Contain("20").And.Contain("14"));
            Assert.That(offer.TooltipText, Does.Contain("Buy").And.Contain("Sell"));
            Assert.That(menu.FindChildren("Buy", "Button", true, false).Count, Is.Zero);
            Assert.That(menu.FindChildren("Sell", "Button", true, false).Count, Is.Zero);
            var sort = vendor.GetNode<OptionButton>("FilterToolbar/SortSelector");
            Assert.That(sort.IsItemDisabled(2), Is.True, "Vendor stock must not expose a custom arrangement.");
            sort.Select(1); sort.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            Assert.That(((VendorOfferBinding)vendor.Cells[0].Binding!).DefinitionIndex, Is.EqualTo(iron));
            Search(vendor, "iron");
            Assert.That(vendor.Cells.Count, Is.EqualTo(1));
            Assert.That(((VendorOfferBinding)vendor.Cells[0].Binding!).Quantity, Is.Zero);
            Assert.That(sort.Disabled, Is.True);
            Search(vendor, "");
            var tabs = vendor.GetNode<TabBar>("%CategoryTabs");
            var weaponTab = FindTab(tabs, "weapons");
            tabs.CurrentTab = weaponTab;
            tabs.EmitSignal(TabBar.SignalName.TabChanged, (long)weaponTab);
            Assert.That(vendor.Cells.Count, Is.Zero);
            var filter = vendor.GetNode<MenuButton>("FilterToolbar/WeaponFilter");
            Assert.That(filter.Visible, Is.True);
            filter.GetPopup().EmitSignal(PopupMenu.SignalName.IdPressed, 2L);
            Assert.That(vendor.Cells.Count, Is.Zero);
            tabs.CurrentTab = 0; tabs.EmitSignal(TabBar.SignalName.TabChanged, 0L);
            Assert.That(vendor.Cells.Count, Is.EqualTo(2));
            Search(cargo, "nothing matches");
            Assert.That(cargo.Cells.Count, Is.EqualTo(inventory.InventorySnapshot.EmptyAddresses.Count));
            Assert.That(vendor.Cells.Count, Is.EqualTo(2), "Both participants keep independent view state.");
            Assert.That(menu.GetNode<Label>("%Balances").Text, Does.Contain("1000").And.Contain("5000"));
        }
        finally { menu.Free(); network.Free(); world.Free(); }
    }

    [Test]
    public void ControlClickBuysAndSellsChosenQuantityOnlyAfterAuthoritativeSimulation()
    {
        using var fixture = new TradingMenuFixture();
        fixture.Quantity("3");
        var startingBalance = fixture.Account.Balance;
        var startingStock = fixture.Trader.Stock[fixture.ResourceSlot];
        var unitBuy = ResourcePricing.PurchaseUnitPrice(fixture.Resource, GameplayDefinitions.Current.TradingPolicy);
        var unitSell = ResourcePricing.SaleUnitPrice(fixture.Resource, GameplayDefinitions.Current.TradingPolicy);
        var offer = fixture.Offer;
        Click(offer, control: true);
        Assert.That(fixture.Network.TradePending, Is.True);
        Assert.That(fixture.Account.Balance, Is.EqualTo(startingBalance));
        Click(offer, control: true);
        fixture.Step();
        Assert.That(fixture.Account.Balance, Is.EqualTo(startingBalance - 3 * unitBuy));
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(startingStock - 3));
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + 3));
        fixture.Quantity("2");
        var cargo = fixture.CargoCell;
        Assert.That(cargo.TooltipText, Does.Contain("Sell").And.Contain(unitSell.ToString()));
        Click(cargo, control: true);
        Assert.That(fixture.Network.TradePending, Is.True);
        fixture.Step();
        Assert.That(fixture.Account.Balance, Is.EqualTo(startingBalance - 3 * unitBuy + 2 * unitSell));
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + 1));
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(startingStock - 1));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void NativeDragTradesAcrossParticipantsAndNeverRearrangesVendorStock()
    {
        using var fixture = new TradingMenuFixture();
        fixture.Quantity("2");
        var initialBalance = fixture.Account.Balance;
        var stock = fixture.Trader.Stock[fixture.ResourceSlot];
        var offer = fixture.Offer;
        Click(offer);
        using var drag = offer._GetDragData(Vector2.Zero);
        Assert.That(drag.VariantType, Is.EqualTo(Variant.Type.String));
        Assert.That(ulong.TryParse(drag.AsString(), out var token) && token > 0, Is.True);
        Assert.That(offer._CanDropData(Vector2.Zero, drag), Is.False);
        var vendor = fixture.Vendor;
        Assert.That(vendor._CanDropData(Vector2.Zero, drag), Is.False);
        var emptyCargo = fixture.Cargo.Cells[0];
        Assert.That(emptyCargo._CanDropData(Vector2.Zero, drag), Is.True);
        emptyCargo._DropData(Vector2.Zero, drag);
        Assert.That(fixture.Account.Balance, Is.EqualTo(initialBalance));
        fixture.Step();
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + 2));
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(stock - 2));
        fixture.Quantity("1");
        Click(fixture.CargoCell);
        using var sale = fixture.CargoCell._GetDragData(Vector2.Zero);
        Assert.That(fixture.Cargo._CanDropData(Vector2.Zero, sale), Is.False);
        Assert.That(vendor._CanDropData(Vector2.Zero, sale), Is.True);
        vendor._DropData(Vector2.Zero, sale);
        fixture.Step();
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + 1));
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(stock - 1));
    }

    [Test]
    public void PickUpAndDropClicksTradeButViewChangesAndInvalidQuantitiesCancelCarriedOffers()
    {
        using var fixture = new TradingMenuFixture();
        var stock = fixture.Trader.Stock[fixture.ResourceSlot];
        Click(fixture.Offer);
        Click(fixture.Cargo.Cells[0]);
        Assert.That(fixture.Network.TradePending, Is.True);
        fixture.Step();
        Assert.That(fixture.CargoQuantity, Is.EqualTo(fixture.InitialCargo + 1));
        var offer = fixture.Offer;
        Click(offer);
        using var staleDrag = offer._GetDragData(Vector2.Zero);
        Search(fixture.Vendor, fixture.Resource.DisplayName);
        Assert.That(fixture.Cargo._CanDropData(Vector2.Zero, staleDrag), Is.False);
        fixture.Cargo._DropData(Vector2.Zero, staleDrag);
        Assert.That(fixture.Network.TradePending, Is.False);
        fixture.Quantity("1.5");
        Click(fixture.Offer, control: true);
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.Menu.GetNode<Label>("%Totals").Text, Does.Contain("positive whole"));
        fixture.Quantity("0");
        Click(fixture.CargoCell, control: true);
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(stock - 1));
    }

    [Test]
    public void CargoArrangementDoesNotTradeAndARefreshedSessionInvalidatesCarriedQuotes()
    {
        using var fixture = new TradingMenuFixture();
        Click(fixture.Offer, control: true);
        fixture.Step();
        var balance = fixture.Account.Balance;
        var stock = fixture.Trader.Stock[fixture.ResourceSlot];
        var source = fixture.CargoCell;
        var sourceId = ((ItemCellBinding)source.Binding!).Entity!.Id;
        ClickableIcon? destination = null;
        foreach (var cell in fixture.Cargo.Cells)
            if (cell.Binding is ItemCellBinding { Entity: null }) { destination = cell; break; }
        Assert.That(destination, Is.Not.Null);
        Click(source);
        using var arrangement = source._GetDragData(Vector2.Zero);
        Assert.That(destination!._CanDropData(Vector2.Zero, arrangement), Is.True);
        destination._DropData(Vector2.Zero, arrangement);
        Assert.That(((ItemCellBinding)destination.Binding!).Entity!.Id, Is.EqualTo(sourceId));
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.Account.Balance, Is.EqualTo(balance));
        Assert.That(fixture.Trader.Stock[fixture.ResourceSlot], Is.EqualTo(stock));
        var offer = fixture.Offer;
        Click(offer);
        using var quote = offer._GetDragData(Vector2.Zero);
        fixture.Network.OpenTrading(fixture.Trader.StationId);
        Assert.That(fixture.Cargo._CanDropData(Vector2.Zero, quote), Is.False);
        fixture.Cargo._DropData(Vector2.Zero, quote);
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.Account.Balance, Is.EqualTo(balance));
    }

    [Test]
    public void ClosingReleasesCellHandlersAndInvalidatesOutstandingDrag()
    {
        using var fixture = new TradingMenuFixture();
        var offer = fixture.Offer;
        Click(offer);
        using var drag = offer._GetDragData(Vector2.Zero);
        var target = fixture.Cargo.Cells[0];
        fixture.Menu.Unbind();
        Assert.That(offer.DragRequested, Is.Null);
        Assert.That(offer.DropRequested, Is.Null);
        Assert.That(target.DropValidated, Is.Null);
        Assert.That(target._CanDropData(Vector2.Zero, drag), Is.False);
        Click(offer, control: true);
        Assert.That(fixture.Network.TradePending, Is.False);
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
            if (cell.Binding is VendorOfferBinding offer && offer.DefinitionIndex == definition) return cell;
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

    private static void Click(ClickableIcon cell, bool control = false)
    {
        using var pressed = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, CtrlPressed = control };
        cell._GuiInput(pressed);
    }

    private static void SetView(NetworkManager network, StationBoardingMenu menu, TraderView view)
    {
        typeof(NetworkManager).GetProperty("CurrentTrader")!.SetValue(network, view);
        typeof(StationBoardingMenu).GetMethod("RefreshTrading", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(menu, null);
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
        internal InventoryContainer Vendor => Menu.GetNode<InventoryContainer>("%StationInventory/InventoryContainer");
        internal InventoryContainer Cargo => Menu.GetNode<InventoryContainer>("%PlayerInventory/InventoryContainer");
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
                if (world.Traders[candidate.Id].Catalogue.Count > 0) { station = candidate; break; }
            Trader = world.Traders[station.Id];
            Assert.That(Trader.Catalogue.Count, Is.GreaterThan(0));
            ResourceSlot = 0;
            Resource = (ResourceItemDefinition)GameplayDefinitions.Current.Items.All[ResourceIndex];
            InitialCargo = CargoQuantity;
            ship.GlobalPosition = station.Position;
            Assert.That(Network.RequestStationPermission(station.Id), Is.True);
            ship.GlobalPosition = station.Position + station.Definition.HubPoints[ship.Docking.HubIndex];
            Assert.That(Network.RequestStationLanding(), Is.True);
            _tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
            world.StepStationDocking(new(_tick));
            Menu = CreateMenu(menuParent);
            Menu.Bind(ship.InventoryController, station.Definition.DisplayName, Network, station.Id);
            Assert.That(Network.CurrentTrader, Is.Not.Null);
        }

        internal void Quantity(string text)
        {
            var quantity = Menu.GetNode<LineEdit>("%Quantity");
            quantity.Text = text;
            quantity.EmitSignal(LineEdit.SignalName.TextChanged, text);
        }

        internal void Step() => Network.GameplaySimulation.Step(++_tick, _ => true, (_, _, _) => { });
        public void Dispose() { Menu.Free(); Context.Dispose(); }
    }
}
