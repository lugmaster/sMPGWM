using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class StationBoardingMenu : GameOverlayMenu
{
    protected override string ScreenTitle => "Station Trading";
    private readonly ItemVisuals _visuals = new();
    private readonly InventoryViewState _cargoState = new();
    private readonly Dictionary<ClickableIcon, bool> _cells = new();
    private IInventoryView? _inventory;
    private NetworkManager? _network;
    private InventoryContainer _stationView = null!, _playerView = null!;
    private ItemPointerOverlay _pointer = null!;
    private LineEdit _quantity = null!;
    private Label _balances = null!, _totals = null!, _status = null!;
    private TradingCarryState? _carried;
    private ClickableIcon? _sourceIcon;
    private ulong _dragToken;
    private bool _nativeDrag, _dropping;

    protected override void OnReady()
    {
        base.OnReady();
        _stationView = GetNode<InventoryContainer>("%StationInventory/InventoryContainer");
        _playerView = GetNode<InventoryContainer>("%PlayerInventory/InventoryContainer");
        _quantity = GetNode<LineEdit>("%Quantity");
        _balances = GetNode<Label>("%Balances");
        _totals = GetNode<Label>("%Totals");
        _status = GetNode<Label>("%TradeStatus");
        _pointer = GetNode<ItemPointerOverlay>("TradePointer");
        _stationView.Bind(new InventoryViewState(), offers: true);
        _playerView.Bind(_cargoState);
        _stationView.CellCreated += RegisterVendor;
        _playerView.CellCreated += RegisterCargo;
        _stationView.ViewChanging += CancelCarry;
        _playerView.ViewChanging += CancelCarry;
        _stationView.CellsRemapping += CancelCarry;
        _playerView.CellsRemapping += CancelCarry;
        _stationView.ViewChanged += RefreshVendor;
        _playerView.ViewChanged += RefreshPlayer;
        _stationView.DropValidated = data => CanDrop(true, data);
        _playerView.DropValidated = data => CanDrop(false, data);
        _stationView.DropRequested = data => Drop(true, data);
        _playerView.DropRequested = data => Drop(false, data);
        _stationView.GetNode<ItemGrid>("%ItemGrid").GuiInput += VendorPanelInput;
        _playerView.GetNode<ItemGrid>("%ItemGrid").GuiInput += CargoPanelInput;
        _quantity.TextChanged += QuantityChanged;
        _quantity.FocusEntered += CancelCarry;
        KeyBindingSettings.BindingsChanged += RefreshBindings;
        RefreshBindings();
        RefreshTrading();
    }

    internal void Bind(IInventoryView inventory, string stationName, NetworkManager? network, long stationId)
    {
        Unbind();
        foreach (var cell in _stationView.Cells) RegisterVendor(cell);
        foreach (var cell in _playerView.Cells) RegisterCargo(cell);
        _inventory = inventory;
        _inventory.Changed += RefreshInventory;
        _network = network;
        if (_network != null) _network.TradingChanged += RefreshTrading;
        GetNode<Label>("%StationInventory/InventoryLabel").Text = stationName;
        GetNode<Label>("%PlayerInventory/InventoryLabel").Text = "Ship Cargo";
        _network?.OpenTrading(stationId);
        RefreshTrading();
    }

    internal void Unbind()
    {
        CancelCarry();
        foreach (var cell in new List<ClickableIcon>(_cells.Keys)) Unregister(cell);
        if (_inventory != null) _inventory.Changed -= RefreshInventory;
        _inventory = null;
        if (_network != null)
        {
            _network.TradingChanged -= RefreshTrading;
            _network.CloseTrading();
        }
        _network = null;
    }

    private void RefreshBindings() => GetNode<Label>("%DepartureHint").Text =
        "Drag between inventories or Ctrl+left-click to trade  |  Right-click to cancel  |  " +
        StationInputBindings.Label("LiftOff") + ": Lift Off";

    private void RefreshTrading()
    {
        if (_stationView == null) return;
        CancelCarry();
        RefreshVendor();
        RefreshPlayer();
        var account = _network?.GameWorld.LocalParticipant?.Account;
        _balances.Text = $"Your credits: {(account == null ? "..." : account.Balance.ToString(CultureInfo.InvariantCulture))}  |  Trader credits: {(_network?.CurrentTrader is { } view ? view.Balance.ToString(CultureInfo.InvariantCulture) : "...")}";
        _status.Text = _network?.CurrentTrader is { Definitions.Count: 0 } ? "This system has no resources to trade." :
            Feedback(_network?.TradeFeedback ?? "Loading offers...");
        RefreshQuantity();
    }

    private void RefreshVendor()
    {
        if (_network?.CurrentTrader is { } view) _stationView.RenderOffers(view, _visuals);
        else _stationView.ClearOffers();
    }

    private void RefreshPlayer()
    {
        if (_inventory != null) RefreshInventory(_inventory.InventorySnapshot);
    }

    private void RefreshInventory(InventorySnapshot snapshot)
    {
        CancelCarry();
        _playerView.Render(snapshot, _visuals, DecorateCargo);
    }

    private void DecorateCargo(ClickableIcon icon, ItemCellBinding binding)
    {
        if (binding.Entity is not { } item) return;
        var display = ItemDisplayFormatter.Create(item);
        var index = DefinitionIndex(item.DefinitionId);
        var offer = OfferIndex(index);
        var tooltip = display.Tooltip;
        if (offer >= 0 && item.ItemDefinition is ResourceItemDefinition resource)
        {
            var policy = GameplayDefinitions.Current.TradingPolicy;
            tooltip += $"\nBuy: {ResourcePricing.PurchaseUnitPrice(resource, policy)} credits each" +
                $"\nSell: {ResourcePricing.SaleUnitPrice(resource, policy)} credits each\nDrop in trader inventory or Ctrl+left-click to sell.";
        }
        else tooltip += "\nThis trader does not buy this item.";
        icon.SetDisplay(ItemIconResolver.Item(item.ItemDefinition), display with { Tooltip = tooltip });
    }

    private static int DefinitionIndex(string id)
    {
        var definitions = GameplayDefinitions.Current.Items.All;
        for (var index = 0; index < definitions.Count; index++) if (definitions[index].Id == id) return index;
        return -1;
    }

    private int OfferIndex(int definition)
    {
        if (_network?.CurrentTrader is not { } view) return -1;
        for (var index = 0; index < view.Definitions.Count; index++) if (view.Definitions[index] == definition) return index;
        return -1;
    }

    private void RegisterVendor(ClickableIcon icon) => Register(icon, true);
    private void RegisterCargo(ClickableIcon icon) => Register(icon, false);
    private void Register(ClickableIcon icon, bool vendor)
    {
        if (!_cells.TryAdd(icon, vendor)) return;
        icon.InputReceived += CellInput;
        icon.HoverChanged += CellHover;
        icon.Exiting += Unregister;
        icon.DragRequested = BeginDrag;
        icon.DropValidated = (target, data) => _cells.TryGetValue(target, out var side) && CanDrop(side, data, target);
        icon.DropRequested = (target, data) => { if (_cells.TryGetValue(target, out var side)) Drop(side, data, target); };
    }

    private void Unregister(ClickableIcon icon)
    {
        if (!_cells.Remove(icon)) return;
        if (_sourceIcon == icon) CancelCarry();
        icon.InputReceived -= CellInput;
        icon.HoverChanged -= CellHover;
        icon.Exiting -= Unregister;
        icon.DragRequested = null;
        icon.DropValidated = null;
        icon.DropRequested = null;
    }

    private void CellInput(ClickableIcon icon, InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true } mouse || !_cells.TryGetValue(icon, out var vendor)) return;
        if (mouse.ButtonIndex == MouseButton.Right) { CancelCarry(); icon.AcceptEvent(); return; }
        if (mouse.ButtonIndex != MouseButton.Left || _nativeDrag) return;
        if (mouse.CtrlPressed)
        {
            CancelCarry();
            if (PickUp(icon, vendor)) Submit();
        }
        else if (_carried != null)
        {
            if (icon == _sourceIcon) CancelCarry();
            else Place(vendor, icon);
        }
        else PickUp(icon, vendor);
        icon.AcceptEvent();
    }

    private bool PickUp(ClickableIcon icon, bool vendor)
    {
        if (_network == null || _network.TradePending || _network.CurrentTrader is not { } view ||
            _network.GameWorld.LocalParticipant is not { Account: { } account } player || _inventory == null ||
            !TryQuantity(out var quantity)) return false;
        var definition = -1;
        ItemEntityId? cargo = null;
        if (vendor && icon.Binding is VendorOfferBinding offer)
        {
            if (offer.Quantity <= 0) { _status.Text = "Insufficient station stock."; return false; }
            definition = offer.DefinitionIndex;
        }
        else if (!vendor && icon.Binding is ItemCellBinding { Entity: { } item })
        { definition = DefinitionIndex(item.DefinitionId); cargo = item.Id; }
        if (definition < 0) return false;
        _carried = new(definition, quantity, vendor, account.RuntimeId, account.Revision,
            _inventory.InventorySnapshot.Revision, view.Revision, view.Token, player.ControlGeneration, cargo);
        _sourceIcon = icon;
        icon.DismissTooltip();
        icon.Modulate = new Color(1f, 0.85f, 0.4f);
        UpdateCarryDisplay();
        return true;
    }

    private bool CarryCurrent() => _carried is { } carry && _network?.TradePending == false &&
        _network.CurrentTrader is { } view && view.Token == carry.Token && view.Revision == carry.TraderRevision &&
        _network.GameWorld.LocalParticipant is { Account: { } account } player && account.RuntimeId == carry.AccountId &&
        account.Revision == carry.AccountRevision && player.ControlGeneration == carry.ControlGeneration &&
        _inventory?.InventorySnapshot.Revision == carry.InventoryRevision;

    private string? Rejection()
    {
        if (!CarryCurrent()) return "The quote changed. Pick up the item again.";
        var carry = _carried!;
        var index = OfferIndex(carry.Definition);
        if (index < 0) return "This trader does not buy this item.";
        var trader = _network!.CurrentTrader!;
        var definition = (ResourceItemDefinition)GameplayDefinitions.Current.Items.All[carry.Definition];
        var policy = GameplayDefinitions.Current.TradingPolicy;
        long total;
        try { total = ResourcePricing.Total(carry.Purchase ? ResourcePricing.PurchaseUnitPrice(definition, policy) : ResourcePricing.SaleUnitPrice(definition, policy), carry.Quantity); }
        catch (OverflowException) { return "Quantity exceeds the supported trade total."; }
        if (carry.Purchase)
        {
            if (trader.Stock[index] < carry.Quantity) return "Insufficient station stock.";
            if (_network.GameWorld.LocalParticipant!.Account!.Balance < total) return "Insufficient player funds.";
        }
        else
        {
            long available = 0;
            foreach (var item in _inventory!.InventorySnapshot.Slots)
                if (item?.DefinitionId == definition.Id) available += item.Count;
            if (available < carry.Quantity) return "Insufficient matching resources in cargo.";
            if (trader.Capacity - trader.Stock[index] < carry.Quantity) return "Trader capacity reached.";
            if (trader.Balance < total) return "Insufficient trader funds.";
        }
        return null;
    }

    private void Submit()
    {
        var rejection = Rejection();
        var carry = _carried;
        CancelCarry();
        if (rejection != null) { _status.Text = rejection; return; }
        if (!_network!.RequestTrade(carry!.Definition, carry.Quantity, carry.Purchase))
            _status.Text = "Trading unavailable. Reopen boarding to refresh offers.";
    }

    private Variant BeginDrag(ClickableIcon icon)
    {
        if (_sourceIcon != icon || !CarryCurrent()) return default;
        _nativeDrag = true;
        _dragToken = RuntimeIds.Next();
        _pointer.SetDragPreviewFor(icon, icon.IconTexture);
        UpdateCarryDisplay();
        return _dragToken.ToString(CultureInfo.InvariantCulture);
    }

    private bool CanDrop(bool vendor, Variant data, ClickableIcon? target = null) =>
        data.VariantType == Variant.Type.String && ulong.TryParse(data.AsString(), out var token) && token != 0 &&
        token == _dragToken && _nativeDrag && CanPlace(vendor, target);

    private bool CanPlace(bool vendor, ClickableIcon? target)
    {
        if (!CarryCurrent()) return false;
        if (_carried!.Purchase != vendor) return Rejection() == null;
        return !vendor && _cargoState.CanArrange && _carried.CargoEntity != null && target?.Binding is ItemCellBinding { VisualSlot: not null };
    }

    private void Place(bool vendor, ClickableIcon? target = null)
    {
        if (_carried == null) return;
        if (_carried.Purchase != vendor) { Submit(); return; }
        if (!vendor && CanPlace(false, target) && target!.Binding is ItemCellBinding { VisualSlot: { } slot })
        {
            _cargoState.Place(_carried.CargoEntity!.Value, slot);
            CancelCarry();
            RefreshPlayer();
        }
        else _status.Text = vendor ? "Trader offers cannot be rearranged." : "Choose the trader inventory to sell.";
    }

    private void Drop(bool vendor, Variant data, ClickableIcon? target = null)
    {
        if (!CanDrop(vendor, data, target)) return;
        _dropping = true;
        try { Place(vendor, target); }
        finally { CancelCarry(); _dropping = false; }
    }

    private void VendorPanelInput(InputEvent input) => PanelInput(true, input);
    private void CargoPanelInput(InputEvent input) => PanelInput(false, input);
    private void PanelInput(bool vendor, InputEvent input)
    {
        if (_carried != null && !_nativeDrag && input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        { Place(vendor); (vendor ? _stationView : _playerView).AcceptEvent(); }
    }

    private void CellHover(ClickableIcon icon, bool entered)
    {
        if (_carried != null) UpdateCarryDisplay();
    }

    private void UpdateCarryDisplay()
    {
        if (_carried is not { } carry) return;
        var definition = GameplayDefinitions.Current.Items.All[carry.Definition];
        var rejection = Rejection();
        var action = carry.Purchase ? "Buy" : "Sell";
        var total = "";
        if (definition is ResourceItemDefinition resource)
            try
            {
                var policy = GameplayDefinitions.Current.TradingPolicy;
                var unit = carry.Purchase ? ResourcePricing.PurchaseUnitPrice(resource, policy) : ResourcePricing.SaleUnitPrice(resource, policy);
                total = $" for {ResourcePricing.Total(unit, carry.Quantity)} credits";
            }
            catch (OverflowException) { }
        long cargo = 0;
        if (_inventory != null)
            foreach (var item in _inventory.InventorySnapshot.Slots)
                if (item?.DefinitionId == definition.Id) cargo += item.Count;
        _totals.Text = $"{action} {carry.Quantity} x {definition.DisplayName}{total} | In cargo: {cargo}";
        _pointer.UpdateDisplay(_sourceIcon?.IconTexture, rejection ?? $"{action} {carry.Quantity}: drop in {(carry.Purchase ? "ship cargo" : "trader inventory")}", !_nativeDrag);
    }

    private void CancelCarry()
    {
        _carried = null;
        _dragToken = 0;
        if (IsInstanceValid(_sourceIcon)) _sourceIcon!.Modulate = _sourceIcon.DisplayModulate;
        _sourceIcon = null;
        if (IsInstanceValid(_pointer)) _pointer.Clear();
        var cancelDrag = _nativeDrag && !_dropping && IsInsideTree();
        _nativeDrag = false;
        if (cancelDrag) GetViewport().GuiCancelDrag();
        if (_totals != null) RefreshQuantity();
    }

    private bool TryQuantity(out long quantity) => long.TryParse(_quantity.Text, NumberStyles.None,
        CultureInfo.InvariantCulture, out quantity) && quantity > 0;
    private void QuantityChanged(string _) { CancelCarry(); RefreshQuantity(); }
    private void RefreshQuantity() => _totals.Text = TryQuantity(out var quantity)
        ? $"Trade quantity: {quantity}. Pick up an item or Ctrl+left-click. Prices are in item tooltips."
        : "Enter a positive whole quantity.";

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut || what == NotificationDragEnd && _nativeDrag)
            CancelCarry();
    }

    public override void _Input(InputEvent input)
    {
        if (_carried == null || input is not InputEventMouseButton { Pressed: true } mouse) return;
        if (mouse.ButtonIndex == MouseButton.Right) { CancelCarry(); GetViewport().SetInputAsHandled(); }
        else if (mouse.ButtonIndex == MouseButton.Left)
        {
            var hovered = GetViewport().GuiGetHoveredControl();
            if (hovered == null || !_stationView.IsAncestorOf(hovered) && !_playerView.IsAncestorOf(hovered) &&
                hovered != _stationView && hovered != _playerView) CancelCarry();
        }
    }

    private static string Feedback(string message) => message switch
    {
        "InsufficientPlayerFunds" => "Insufficient player funds.",
        "InsufficientTraderFunds" => "Insufficient trader funds.",
        "InsufficientStock" => "Insufficient station stock.",
        "InsufficientCargo" => "Insufficient matching resources in cargo.",
        "TraderCapacityReached" => "Trader capacity reached.",
        "CargoFull" => "Ship cargo is full.",
        "StaleState" => "The quote changed. Review the refreshed offers before trading again.",
        "Overflow" or "InvalidQuantity" => "Quantity exceeds the supported trade total.",
        "UnknownResource" => "This resource is not offered by this station.",
        "InstallationFailed" => "Trade could not be completed. No items or credits changed.",
        "Busy" => "Trading is busy. Please try again.",
        _ => message
    };

    public override void _ExitTree()
    {
        Unbind();
        KeyBindingSettings.BindingsChanged -= RefreshBindings;
        foreach (var cell in new List<ClickableIcon>(_cells.Keys)) Unregister(cell);
        if (_stationView != null)
        {
            _stationView.CellCreated -= RegisterVendor; _stationView.ViewChanging -= CancelCarry;
            _stationView.CellsRemapping -= CancelCarry; _stationView.ViewChanged -= RefreshVendor;
            _stationView.GetNode<ItemGrid>("%ItemGrid").GuiInput -= VendorPanelInput;
            _stationView.DropValidated = null; _stationView.DropRequested = null; _stationView.Unbind();
        }
        if (_playerView != null)
        {
            _playerView.CellCreated -= RegisterCargo; _playerView.ViewChanging -= CancelCarry;
            _playerView.CellsRemapping -= CancelCarry; _playerView.ViewChanged -= RefreshPlayer;
            _playerView.GetNode<ItemGrid>("%ItemGrid").GuiInput -= CargoPanelInput;
            _playerView.DropValidated = null; _playerView.DropRequested = null; _playerView.Unbind();
        }
        base._ExitTree();
    }
}
