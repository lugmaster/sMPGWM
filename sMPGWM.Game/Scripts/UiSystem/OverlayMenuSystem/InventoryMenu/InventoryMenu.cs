using System.Collections.Generic;
using System;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.HudSystem.Hotbar;
using sMPGWM.Scripts.UiSystem.Items;
using ClickableIcon = sMPGWM.Scripts.UtilitySystem.UiComponents.ClickableIcon;
using GameOverlayMenu = sMPGWM.Scripts.UtilitySystem.UiComponents.GameOverlayMenu;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class InventoryMenu : GameOverlayMenu
{
    internal NetworkManager? NetworkManager;
    protected override string ScreenTitle => "Ship Management";
    private readonly HashSet<ClickableIcon> _cells = new();
    private IInventoryView? _inventory;
    private IEquipmentView? _equipment;
    private InventoryViewState _viewState = null!;
    private InventoryContainer _inventoryView = null!;
    private EquipmentContainer _equipmentView = null!;
    private ItemVisuals _visuals = null!;
    private ItemInteractionController? _interaction;
    private ItemHotbarController? _hotbar;
    private ItemPointerOverlay? _pointerOverlay;
    private ClickableIcon? _sourceIcon;
    private Texture2D? _carriedTexture;
    private ClickableIcon? _hoverIcon;
    private ClickableIcon? _pressedIcon;
    private ItemCellBinding? _pressedBinding;
    private long _mappingVersion;
    private long _pressedVersion;
    private bool _nativeDrag;
    private bool _dropping;
    private bool _presentationOnly;
    private bool _subscribed;
    private InventorySnapshot? _inventorySnapshot;
    private EquipmentSnapshot? _equipmentSnapshot;
    private readonly Action<ClickableIcon, InputEvent> _cellInput;
    private readonly Action<ClickableIcon, bool> _cellHover;
    private readonly Action<ClickableIcon> _cellExiting;
    private readonly Func<ClickableIcon, Variant> _dragRequested;
    private readonly Func<ClickableIcon, Variant, bool> _dropValidated;
    private readonly Action<ClickableIcon, Variant> _dropRequested;
    internal bool IsCarrying => _interaction?.IsCarrying == true;

    public InventoryMenu()
    {
        _cellInput = OnCellInput;
        _cellHover = OnCellHoverChanged;
        _cellExiting = UnregisterCell;
        _dragRequested = BeginNativeDrag;
        _dropValidated = CanDrop;
        _dropRequested = Drop;
    }

    internal void SetPointerOverlay(ItemPointerOverlay overlay)
    {
        CancelInteraction();
        _pointerOverlay = overlay;
    }

    internal void BindHotbar(ItemHotbarController? controller, HotbarControl view)
    {
        UnbindHotbar();
        if (controller == null) return;
        _hotbar = controller;
        _interaction?.BindHotbar(controller);
        if (_hotbar != null) _hotbar.Changed += OnViewChanging;
        foreach (var icon in view.Icons) RegisterCell(icon);
    }

    internal void UnbindHotbar()
    {
        CancelInteraction();
        if (_hotbar != null) _hotbar.Changed -= OnViewChanging;
        _hotbar = null;
        _interaction?.BindHotbar(null);
        foreach (var cell in new List<ClickableIcon>(_cells))
            if (cell.Binding is ItemCellBinding { IsHotbar: true }) UnregisterCell(cell);
    }

    internal void SetInteraction(IItemTransfers? transfers, ulong session)
    {
        CancelInteraction();
        _interaction = transfers == null ? null : new ItemInteractionController(transfers);
        _interaction?.SetSession(session);
        if (_interaction != null)
        {
            _interaction.Placement = PlaceVisual;
            _interaction.Placed = (source, target) =>
            {
                if (source.Address < 0 && target.VisualSlot is { } slot && _viewState.CanArrange)
                {
                    _viewState.Reconcile(_inventory!.InventorySnapshot);
                    _viewState.Place(source.Entity!.Id, slot);
                    RefreshView();
                }
            };
        }
    }

    private TransferResult? PlaceVisual(ItemCellBinding source, ItemCellBinding target, bool commit)
    {
        if (source.Address < 0 || target.Address < 0) return null;
        if (!_viewState.CanArrange || target.VisualSlot == null) return TransferResult.IncompatiblePlacement;
        if (target.Entity != null && source.Entity!.DefinitionId == target.Entity.DefinitionId && source.Entity.ItemDefinition.CanStack)
            return null;
        if (commit)
        {
            _viewState.Place(source.Entity!.Id, target.VisualSlot.Value);
            RefreshView();
        }
        return TransferResult.Success;
    }

    internal void Bind(IInventoryView inventory, IEquipmentView equipment, InventoryViewState state)
    {
        BindPresentation(inventory, equipment, state);
        _presentationOnly = false;
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        if (!IsNodeReady()) return;
        RefreshPrepared();
        _equipmentView.RenderGroups(equipment.Definitions, equipment.EquipmentSnapshot, NetworkManager);
        Subscribe();
        foreach (var cell in _inventoryView.Cells) RegisterCell(cell);
        foreach (var cell in _equipmentView.Cells) RegisterCell(cell);
    }

    private void BindPresentation(IInventoryView inventory, IEquipmentView equipment, InventoryViewState state)
    {
        if (ReferenceEquals(_inventory, inventory) && ReferenceEquals(_equipment, equipment) && ReferenceEquals(_viewState, state)) return;
        Unbind();
        _presentationOnly = true;
        _inventory = inventory;
        _equipment = equipment;
        _visuals = new ItemVisuals();
        _viewState = state;
        if (IsNodeReady()) BindViews();
    }

    internal async Task PrepareAsync(IInventoryView inventory, IEquipmentView equipment, InventoryViewState state, Func<Task> yield)
    {
        BindPresentation(inventory, equipment, state);
        Suspend();
        await yield();
        var snapshot = inventory.InventorySnapshot;
        if (!ReferenceEquals(_inventorySnapshot, snapshot))
        {
            await _inventoryView.PrepareAsync(snapshot, state, _visuals, yield);
            _inventorySnapshot = snapshot;
        }
        await yield();
        var equipmentSnapshot = equipment.EquipmentSnapshot;
        if (!ReferenceEquals(_equipmentSnapshot, equipmentSnapshot))
        {
            await _equipmentView.PrepareAsync(equipment.Definitions, equipmentSnapshot, _visuals, yield);
            await yield();
            _equipmentView.RenderGroups(equipment.Definitions, equipmentSnapshot, NetworkManager);
            _equipmentSnapshot = equipmentSnapshot;
        }
        RefreshPrepared();
    }

    internal bool RefreshPrepared()
    {
        var changed = false;
        if (_inventory != null && !InventoryCurrent(_inventory.InventorySnapshot))
        {
            RefreshInventory(_inventory.InventorySnapshot);
            changed = true;
        }
        if (_equipment != null && !EquipmentCurrent(_equipment.EquipmentSnapshot))
        {
            RefreshEquipment(_equipment.EquipmentSnapshot);
            changed = true;
        }
        return changed;
    }

    protected override void OnReady()
    {
        base.OnReady();
        _inventoryView = GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
        _equipmentView = GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer");
        if (_inventory == null) return;
        BindViews();
        RefreshPrepared();
        if (!_presentationOnly) Subscribe();
    }

    private void BindViews()
    {
        _inventoryView.Bind(_viewState);
        _inventoryView.CellCreated += RegisterCell;
        _equipmentView.CellCreated += RegisterCell;
        _equipmentView.ViewChanging += OnViewChanging;
        _inventoryView.ViewChanging += OnViewChanging;
        _inventoryView.CellsRemapping += OnCellsRemapping;
        _inventoryView.ViewChanged += RefreshView;
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        _inventory!.Changed += RefreshInventory;
        _equipment!.Changed += RefreshEquipment;
        if (NetworkManager != null) NetworkManager.WeaponGroupRequestFinished += RefreshGroups;
    }

    private void RefreshGroups() { if (_equipment != null) RefreshEquipment(_equipment.EquipmentSnapshot); }

    internal void Suspend()
    {
        DismissTooltips();
        SetInteraction(null, 0UL);
        UnbindHotbar();
        if (_subscribed)
        {
            if (NetworkManager != null) NetworkManager.WeaponGroupRequestFinished -= RefreshGroups;
            if (_inventory != null) _inventory.Changed -= RefreshInventory;
            if (_equipment != null) _equipment.Changed -= RefreshEquipment;
            _subscribed = false;
        }
        foreach (var cell in new List<ClickableIcon>(_cells)) UnregisterCell(cell);
        if (_inventoryView != null)
        {
            _inventoryView.GetNode<OptionButton>("FilterToolbar/SortSelector").GetPopup().Hide();
            _inventoryView.GetNodeOrNull<MenuButton>("FilterToolbar/WeaponFilter")?.GetPopup().Hide();
        }
        _presentationOnly = true;
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
    }

    internal void Unbind()
    {
        Suspend();
        if (_inventoryView != null)
        {
            _inventoryView.CellCreated -= RegisterCell;
            _equipmentView.CellCreated -= RegisterCell;
            _equipmentView.ViewChanging -= OnViewChanging;
            _inventoryView.ViewChanging -= OnViewChanging;
            _inventoryView.CellsRemapping -= OnCellsRemapping;
            _inventoryView.ViewChanged -= RefreshView;
            _inventoryView.Unbind();
        }
        _inventory = null;
        _equipment = null;
        _inventorySnapshot = null;
        _equipmentSnapshot = null;
    }

    private void RegisterCell(ClickableIcon cell)
    {
        if (_presentationOnly || !_cells.Add(cell)) return;
        cell.InputReceived += _cellInput;
        cell.HoverChanged += _cellHover;
        cell.Exiting += _cellExiting;
        cell.DragRequested = _dragRequested;
        cell.DropValidated = _dropValidated;
        cell.DropRequested = _dropRequested;
    }

    private void UnregisterCell(ClickableIcon cell)
    {
        if (!_cells.Remove(cell)) return;
        cell.InputReceived -= _cellInput;
        cell.HoverChanged -= _cellHover;
        cell.Exiting -= _cellExiting;
        cell.DragRequested = null;
        cell.DropValidated = null;
        cell.DropRequested = null;
    }

    internal void DismissTooltips()
    {
        foreach (var cell in _cells) cell.DismissTooltip();
    }

    public override void _ExitTree() { Unbind(); base._ExitTree(); }
    private bool InventoryCurrent(InventorySnapshot snapshot)
    {
        if (ReferenceEquals(_inventorySnapshot, snapshot)) return true;
        if (_inventorySnapshot == null || _inventorySnapshot.Revision != snapshot.Revision ||
            !SameItems(_inventorySnapshot.Slots, snapshot.Slots)) return false;
        _inventorySnapshot = snapshot;
        return true;
    }

    private bool EquipmentCurrent(EquipmentSnapshot snapshot)
    {
        if (ReferenceEquals(_equipmentSnapshot, snapshot)) return true;
        if (_equipmentSnapshot == null || _equipmentSnapshot.Revision != snapshot.Revision ||
            !_equipmentSnapshot.WeaponGroupConfiguration.SameAs(snapshot.WeaponGroupConfiguration) ||
            !SameItems(_equipmentSnapshot.Slots, snapshot.Slots)) return false;
        _equipmentSnapshot = snapshot;
        return true;
    }

    private static bool SameItems(IReadOnlyList<ItemEntity?> left, IReadOnlyList<ItemEntity?> right)
    {
        if (left.Count != right.Count) return false;
        for (var index = 0; index < left.Count; index++)
            if (left[index] != right[index]) return false;
        return true;
    }

    private void RefreshInventory(InventorySnapshot snapshot)
    {
        if (!InventoryCurrent(snapshot)) RenderInventory(snapshot);
    }

    private void RenderInventory(InventorySnapshot snapshot)
    {
        OnViewChanging();
        _inventoryView.Render(snapshot, _visuals);
        _inventorySnapshot = snapshot;
    }

    private void RefreshEquipment(EquipmentSnapshot snapshot)
    {
        if (!EquipmentCurrent(snapshot))
        {
            OnViewChanging();
            _equipmentView.Render(_equipment!.Definitions, snapshot, _visuals);
            _equipmentSnapshot = snapshot;
        }
        _equipmentView.RenderGroups(_equipment!.Definitions, snapshot, NetworkManager);
    }
    private void RefreshView() => RenderInventory(_inventory!.InventorySnapshot);
    private void OnViewChanging() { _mappingVersion++; CancelInteraction(); }

    private void OnCellsRemapping()
    {
        if (_nativeDrag) { CancelInteraction(); return; }
        _pressedIcon = null;
        _pressedBinding = null;
        RestoreHighlight(_sourceIcon);
        RestoreHighlight(_hoverIcon);
        _sourceIcon = null;
        _hoverIcon = null;
        DismissTooltips();
    }

    private Variant BeginNativeDrag(ClickableIcon icon)
    {
        if (_interaction == null || _inventory == null || _equipment == null || icon != _pressedIcon ||
            _pressedVersion != _mappingVersion || icon.Binding is not ItemCellBinding binding || binding != _pressedBinding) return default;
        var token = _interaction.BeginDrag(binding, _inventory.InventorySnapshot.Revision, _equipment.EquipmentSnapshot.Revision, _mappingVersion);
        if (token == 0UL) return default;
        _nativeDrag = true;
        _pressedIcon = null;
        DismissTooltips();
        _sourceIcon = icon;
        _carriedTexture = icon.IconTexture;
        _pointerOverlay?.SetDragPreviewFor(icon, icon.IconTexture);
        UpdateFeedback(GetViewport().GuiGetHoveredControl() as ClickableIcon);
        return token.ToString();
    }

    private static ulong DragToken(Variant data) =>
        data.VariantType == Variant.Type.String && ulong.TryParse(data.AsString(), out var token) ? token : 0UL;

    private bool CanDrop(ClickableIcon icon, Variant data) => icon.Binding is ItemCellBinding binding &&
        _interaction?.ValidateDrag(DragToken(data), binding) == TransferResult.Success;

    private void Drop(ClickableIcon icon, Variant data)
    {
        if (icon.Binding is not ItemCellBinding binding) return;
        _dropping = true;
        try { _interaction?.Drop(DragToken(data), binding); }
        finally { _dropping = false; CancelInteraction(); }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationDragEnd || !_nativeDrag) return;
        _nativeDrag = false;
        CancelInteraction();
    }

    internal void CancelInteraction()
    {
        _interaction?.Cancel();
        // Button focus outlives the carried item unless explicitly released.
        // Leave toolbar focus alone (for example, when typing in search).
        if (IsInsideTree() && GetViewport().GuiGetFocusOwner() is ClickableIcon focused && _cells.Contains(focused))
            focused.ReleaseFocus();
        _pressedIcon = null;
        _pressedBinding = null;
        RestoreHighlight(_sourceIcon);
        RestoreHighlight(_hoverIcon);
        _sourceIcon = null;
        _hoverIcon = null;
        _carriedTexture = null;
        if (IsInstanceValid(_pointerOverlay)) _pointerOverlay!.Clear();
        if (_nativeDrag && !_dropping && IsInsideTree()) GetViewport().GuiCancelDrag();
    }

    private static void RestoreHighlight(ClickableIcon? icon)
    {
        if (IsInstanceValid(icon)) icon!.Modulate = icon.DisplayModulate;
    }

    public override void _Input(InputEvent @event)
    {
        if (_interaction == null || @event is not InputEventMouseButton mouse || !mouse.Pressed) return;
        if (_nativeDrag)
        {
            if (mouse.ButtonIndex == MouseButton.Right) { CancelInteraction(); GetViewport().SetInputAsHandled(); }
            return;
        }
        var hovered = GetViewport().GuiGetHoveredControl();
        if (hovered is ClickableIcon icon && _cells.Contains(icon)) return;
        for (var ancestor = hovered; ancestor != null; ancestor = ancestor.GetParent() as Control)
            if (ancestor is MenuToolbarControl)
            {
                CancelInteraction();
                return;
            }
        if (!IsCarrying) return;
        CancelInteraction();
        if (hovered == null || (!_inventoryView.IsToolbarControl(hovered) && !_equipmentView.IsToolbarControl(hovered)))
            GetViewport().SetInputAsHandled();
    }

    private void OnCellInput(ClickableIcon icon, InputEvent @event)
    {
        if (_interaction == null || _inventory == null || _equipment == null ||
            @event is not InputEventMouseButton mouse || icon.Binding is not ItemCellBinding binding) return;
        if (mouse.ButtonIndex == MouseButton.Right)
        {
            if (mouse.Pressed)
            {
                CancelInteraction();
                _interaction.Clear(binding);
            }
            icon.AcceptEvent();
            return;
        }
        if (mouse.ButtonIndex != MouseButton.Left || _nativeDrag) return;
        if (mouse.Pressed)
        {
            _pressedIcon = icon;
            _pressedBinding = binding;
            _pressedVersion = _mappingVersion;
            return;
        }
        if (_pressedIcon != icon || _pressedBinding != binding || _pressedVersion != _mappingVersion)
        {
            if (IsCarrying) CancelInteraction();
            return;
        }
        _pressedIcon = null;
        DismissTooltips();
        _interaction.Click(binding, _inventory.InventorySnapshot.Revision, _equipment.EquipmentSnapshot.Revision, _mappingVersion);
        if (_interaction.Source == binding)
        {
            _sourceIcon = icon;
            _carriedTexture = icon.IconTexture;
        }
        if (!IsCarrying) CancelInteraction();
        else UpdateFeedback(icon);
        icon.AcceptEvent();
    }

    private void OnCellHoverChanged(ClickableIcon icon, bool entered) => UpdateFeedback(entered ? icon : null);

    private void UpdateFeedback(ClickableIcon? hovered)
    {
        RestoreHighlight(_hoverIcon);
        _hoverIcon = null;
        if (!IsCarrying || _pointerOverlay == null) return;
        if (_sourceIcon != null)
        {
            _sourceIcon.Modulate = new Color(1f, 0.85f, 0.4f);
        }
        var target = hovered != null && _cells.Contains(hovered) ? hovered.Binding as ItemCellBinding : null;
        var result = target == null ? null : _interaction!.Validate(target);
        if (!IsCarrying) { CancelInteraction(); return; }
        if (target != null && hovered != _sourceIcon)
        {
            _hoverIcon = hovered;
            hovered!.Modulate = result == TransferResult.Success ? new Color(0.5f, 0.85f, 1f) : new Color(1f, 0.6f, 0.4f);
        }
        var feedback = result switch
        {
            TransferResult.Success => target!.IsHotbar ? "Assign or move hotbar link" : "Place item",
            TransferResult.IncompatiblePlacement => "Item does not fit here",
            TransferResult.NoChange when target != null && ItemInteractionController.SameCell(_interaction!.Source!, target)
                => "Cancel placement",
            TransferResult.NoChange when target?.IsHotbar == true => _interaction!.Source!.IsHotbar
                ? "These slots already have the same assignment" : "Already assigned here",
            TransferResult.NoChange => "Stack is full",
            null => "Choose a slot - Right-click to cancel",
            _ => "Placement unavailable"
        };
        _pointerOverlay.UpdateDisplay(_carriedTexture, feedback, !_nativeDrag);
    }
}
