using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.EquipmentSystem;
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
    private readonly InventoryViewState _vendorState = new();
    private readonly Dictionary<ClickableIcon, bool> _cells = new();
    private IInventoryView? _inventory;
    private NetworkManager? _network;
    private InventoryContainer _stationView = null!, _playerView = null!;
    private ItemPointerOverlay _pointer = null!;
    private StackSplitDialog _splitDialog = null!;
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
        _splitDialog = new StackSplitDialog { Name = "StackSplitDialog" };
        AddChild(_splitDialog);
        _splitDialog.Canceled += CancelCarry;
        _splitDialog.CloseRequested += CancelCarry;
        _balances = GetNode<Label>("%Balances");
        _totals = GetNode<Label>("%Totals");
        _status = GetNode<Label>("%TradeStatus");
        _pointer = GetNode<ItemPointerOverlay>("TradePointer");
        _stationView.Bind(_vendorState);
        _playerView.Bind(_cargoState);
        _stationView.CellCreated += RegisterVendor;
        _playerView.CellCreated += RegisterCargo;
        _stationView.ViewChanging += ViewChanging;
        _playerView.ViewChanging += ViewChanging;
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
        if (_network != null)
        {
            _network.TradingChanged += RefreshTrading;
            _network.ItemFeedback += ItemTransferFeedback;
        }
        GetNode<Label>("%StationInventory/InventoryLabel").Text = stationName;
        GetNode<Label>("%PlayerInventory/InventoryLabel").Text = "Ship Cargo";
        _network?.OpenTrading(stationId);
        RefreshTrading();
    }

    internal void Unbind()
    {
        ViewChanging();
        foreach (var cell in new List<ClickableIcon>(_cells.Keys)) Unregister(cell);
        if (_inventory != null) _inventory.Changed -= RefreshInventory;
        _inventory = null;
        if (_network != null)
        {
            _network.TradingChanged -= RefreshTrading;
            _network.ItemFeedback -= ItemTransferFeedback;
            _network.CloseTrading();
        }
        _network = null;
    }

    private void RefreshBindings() => GetNode<Label>("%DepartureHint").Text =
        "Ctrl+click: transfer stack  |  Shift+click: split  |  Shift+right-click: half  |  " +
        StationInputBindings.Label("LiftOff") + ": Lift Off";

    private void RefreshTrading()
    {
        if (_stationView == null) return;
        CancelCarry();
        if (_network is { TradePending: false } && _network.TradeFeedback is not ("" or "Trade completed." or "Stack moved." or "Offers refreshed."))
        {
            _cargoState.ClearPendingPlacement();
            _vendorState.ClearPendingPlacement();
        }
        RefreshVendor();
        RefreshPlayer();
        var account = _network?.GameWorld.LocalParticipant?.Account;
        _balances.Text = $"Your credits: {(account == null ? "..." : account.Balance.ToString(CultureInfo.InvariantCulture))}  |  Trader credits: {(_network?.CurrentTrader is { } view ? view.Balance.ToString(CultureInfo.InvariantCulture) : "...")}";
        _status.Text = _network?.CurrentTrader is { Definitions.Count: 0 } ? "This system has no resources to trade." :
            Feedback(_network?.TradeFeedback ?? "Loading offers...");
        RefreshHint();
    }

    private void RefreshVendor()
    {
        if (_network?.CurrentTrader is { } view) _stationView.Render(view.InventorySnapshot, _visuals, DecorateVendor);
        else _stationView.Clear();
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

    private void DecorateVendor(ClickableIcon icon, ItemCellBinding binding) => DecorateItem(icon, binding, true);
    private void DecorateCargo(ClickableIcon icon, ItemCellBinding binding) => DecorateItem(icon, binding, false);

    private void DecorateItem(ClickableIcon icon, ItemCellBinding binding, bool vendor)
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
                $"\nSell: {ResourcePricing.SaleUnitPrice(resource, policy)} credits each" +
                (vendor ? "\nDrop in cargo or Ctrl+left-click to buy this stack." : "\nDrop in trader inventory or Ctrl+left-click to sell this stack.");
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
        if (input is not InputEventMouseButton { Pressed: true } mouse || !_cells.TryGetValue(icon, out var vendor) ||
            _splitDialog.Visible || _nativeDrag) return;
        var item = (icon.Binding as ItemCellBinding)?.Entity;
        var gesture = StackGesture.Classify(mouse, item?.Count ?? 0);
        if (_carried == null && item != null && gesture is StackGestureAction.SplitDialog or StackGestureAction.PickHalf)
        {
            if (gesture == StackGestureAction.SplitDialog)
            {
                if (_network?.TradePending != false || _network.CurrentTrader is not { } view || _inventory == null) return;
                var binding = icon.Binding;
                var inventoryRevision = _inventory.InventorySnapshot.Revision;
                _splitDialog.ShowFor(item.Count, quantity =>
                {
                    if (!IsInstanceValid(icon) || !ReferenceEquals(icon.Binding, binding) ||
                        !ReferenceEquals(_network?.CurrentTrader, view) || _inventory?.InventorySnapshot.Revision != inventoryRevision) return;
                    PickUp(icon, vendor, quantity);
                });
            }
            else PickUp(icon, vendor, StackGesture.Half(item.Count));
        }
        else if (mouse.ButtonIndex == MouseButton.Right) CancelCarry();
        else if (mouse.ButtonIndex != MouseButton.Left) return;
        else if (gesture == StackGestureAction.TransferStack)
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

    private bool PickUp(ClickableIcon icon, bool vendor, int? quantity = null)
    {
        if (_network == null || _network.TradePending || _network.WeaponGroupRequestPending || _network.CurrentTrader is not { } view ||
            _network.GameWorld.LocalParticipant is not { Account: { } account } player || _inventory == null ||
            icon.Binding is not ItemCellBinding { Entity: { } item } binding) return false;
        var definition = DefinitionIndex(item.DefinitionId);
        if (definition < 0) return false;
        _carried = new(definition, quantity ?? item.Count, vendor, account.RuntimeId, account.Revision,
            _inventory.InventorySnapshot.Revision, view.Revision, view.Token, player.ControlGeneration, item.Id, binding.Address);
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
            var source = _inventory!.InventorySnapshot.Slots[carry.SourceSlot];
            if (source?.Id != carry.SourceItem || source.Count < carry.Quantity) return "The source stack changed.";
            if (carry.Quantity > long.MaxValue - trader.Stock[index]) return "Quantity exceeds the supported station stock.";
            if (trader.Balance < total) return "Insufficient trader funds.";
        }
        return null;
    }

    private void Submit(ItemCellBinding? target = null)
    {
        var rejection = Rejection();
        var carry = _carried;
        var source = SourceItem();
        CancelCarry();
        if (rejection != null) { _status.Text = rejection; return; }
        ExpectPlacement(!carry!.Purchase, target, carry, source);
        if (!_network!.RequestTrade(carry.Definition, carry.SourceItem, carry.Quantity, carry.Purchase, target?.Address ?? -1))
        {
            (carry.Purchase ? _cargoState : _vendorState).ClearPendingPlacement();
            _status.Text = "Trading unavailable. Reopen boarding to refresh offers.";
        }
    }

    private Variant BeginDrag(ClickableIcon icon)
    {
        if (_splitDialog.Visible || _sourceIcon != icon || !CarryCurrent()) return default;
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
        if (_carried!.Purchase != vendor)
        {
            if (Rejection() != null) return false;
            if (target?.Binding is not ItemCellBinding { Entity: { } destination }) return true;
            var definition = GameplayDefinitions.Current.Items.All[_carried.Definition];
            return destination.DefinitionId == definition.Id && destination.Count <= definition.StackLimit - _carried.Quantity;
        }
        if (target?.Binding is not ItemCellBinding binding || binding.Address == _carried.SourceSlot) return false;
        var state = vendor ? _vendorState : _cargoState;
        if (!state.CanArrange || binding.VisualSlot == null) return false;
        var source = SourceItem();
        if (source == null) return false;
        if (binding.Entity == null || binding.Entity.DefinitionId != source.DefinitionId)
            return _carried.Quantity == source.Count || binding.Entity == null;
        var room = source.ItemDefinition.StackLimit - binding.Entity.Count;
        return room > 0 && (_carried.Quantity == source.Count || _carried.Quantity <= room);
    }

    private ItemEntity? SourceItem()
    {
        if (_carried is not { } carry) return null;
        var snapshot = carry.Purchase ? _network?.CurrentTrader?.InventorySnapshot : _inventory?.InventorySnapshot;
        return snapshot != null && carry.SourceSlot >= 0 && carry.SourceSlot < snapshot.Capacity &&
            snapshot.Slots[carry.SourceSlot] is { } item && item.Id == carry.SourceItem ? item : null;
    }

    private void Place(bool vendor, ClickableIcon? target = null)
    {
        if (_carried == null) return;
        if (_carried.Purchase != vendor)
        {
            if (!CanPlace(vendor, target)) { _status.Text = Rejection() ?? "This stack does not fit in that slot."; return; }
            Submit(target?.Binding as ItemCellBinding);
            return;
        }
        if (!CanPlace(vendor, target) || target!.Binding is not ItemCellBinding binding || SourceItem() is not { } source) return;
        var carry = _carried;
        var state = vendor ? _vendorState : _cargoState;
        if (carry.Quantity == source.Count && (binding.Entity == null || binding.Entity.DefinitionId != source.DefinitionId || !source.ItemDefinition.CanStack))
        {
            state.Place(source.Id, binding.VisualSlot!.Value);
            CancelCarry();
            if (vendor) RefreshVendor(); else RefreshPlayer();
            return;
        }
        var quantity = carry.Quantity == source.Count && binding.Entity != null && binding.Entity.DefinitionId == source.DefinitionId
            ? Math.Min(carry.Quantity, source.ItemDefinition.StackLimit - binding.Entity.Count) : carry.Quantity;
        CancelCarry();
        ExpectPlacement(vendor, binding, carry, source);
        if (vendor)
        {
            if (!_network!.RequestTraderTransfer(source.Id, binding.Address, binding.Entity?.Id, quantity))
            {
                _vendorState.ClearPendingPlacement();
                _status.Text = "Trading unavailable. Reopen boarding to refresh inventory.";
            }
        }
        else
        {
            var ship = _network!.GameWorld.LocalParticipant!.ControlledShip!;
            var result = _network.RequestItemTransfer(new TransferRequest(0, ItemCellAddress.Inventory(carry.SourceSlot), source.Id,
                binding.Location, binding.Entity?.Id, carry.InventoryRevision, ship.EquipmentController.Revision, quantity));
            if (result is not (TransferResult.Success or TransferResult.Pending))
            {
                _cargoState.ClearPendingPlacement();
                _status.Text = "Cannot place stack: " + result;
            }
        }
    }

    private void ExpectPlacement(bool vendor, ItemCellBinding? target, TradingCarryState carry, ItemEntity? source)
    {
        if (target is not { Entity: null, VisualSlot: { } visualSlot }) return;
        var snapshot = vendor ? _network!.CurrentTrader!.InventorySnapshot : _inventory!.InventorySnapshot;
        (vendor ? _vendorState : _cargoState).ExpectPlacement(snapshot.Revision, target.Address, visualSlot,
            GameplayDefinitions.Current.Items.All[carry.Definition].Id, carry.Quantity,
            source?.Count == carry.Quantity ? carry.SourceItem : null);
    }

    private void ViewChanging()
    {
        CancelCarry();
        _cargoState.ClearPendingPlacement();
        _vendorState.ClearPendingPlacement();
    }

    private void ItemTransferFeedback(string feedback)
    {
        _cargoState.ClearPendingPlacement();
        _status.Text = feedback;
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
        if (_sourceIcon != null && SourceItem() is { } source)
        {
            var display = ItemDisplayFormatter.Create(source);
            _sourceIcon.SetDisplay(ItemIconResolver.Item(definition), display with { Quantity = source.Count - carry.Quantity });
        }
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
        var sourceIcon = _sourceIcon;
        var vendor = _carried?.Purchase ?? false;
        _sourceIcon = null;
        _carried = null;
        _dragToken = 0;
        var cancelDrag = _nativeDrag && !_dropping && IsInsideTree();
        _nativeDrag = false;
        if (IsInstanceValid(_splitDialog) && _splitDialog.Visible) _splitDialog.Cancel();
        if (IsInstanceValid(sourceIcon) && sourceIcon!.Binding is ItemCellBinding original)
        {
            _visuals.Apply(sourceIcon, original.Entity);
            DecorateItem(sourceIcon, original, vendor);
            sourceIcon.Modulate = sourceIcon.DisplayModulate;
        }
        if (IsInstanceValid(_pointer)) _pointer.Clear();
        if (cancelDrag) GetViewport().GuiCancelDrag();
        if (_totals != null) RefreshHint();
    }

    private void RefreshHint() => _totals.Text = "Move a stack to trade. Shift+click to split; Shift+right-click to pick up half.";

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut || what == NotificationDragEnd && _nativeDrag)
            CancelCarry();
    }

    public override void _Input(InputEvent input)
    {
        if (_splitDialog.Visible || _carried == null || input is not InputEventMouseButton { Pressed: true } mouse) return;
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
        "CargoFull" => "Ship cargo is full.",
        "TraderInventoryFull" => "Trader inventory is full.",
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
            _stationView.CellCreated -= RegisterVendor; _stationView.ViewChanging -= ViewChanging;
            _stationView.CellsRemapping -= CancelCarry; _stationView.ViewChanged -= RefreshVendor;
            _stationView.GetNode<ItemGrid>("%ItemGrid").GuiInput -= VendorPanelInput;
            _stationView.DropValidated = null; _stationView.DropRequested = null; _stationView.Unbind();
        }
        if (_playerView != null)
        {
            _playerView.CellCreated -= RegisterCargo; _playerView.ViewChanging -= ViewChanging;
            _playerView.CellsRemapping -= CancelCarry; _playerView.ViewChanged -= RefreshPlayer;
            _playerView.GetNode<ItemGrid>("%ItemGrid").GuiInput -= CargoPanelInput;
            _playerView.DropValidated = null; _playerView.DropRequested = null; _playerView.Unbind();
        }
        base._ExitTree();
    }
}
