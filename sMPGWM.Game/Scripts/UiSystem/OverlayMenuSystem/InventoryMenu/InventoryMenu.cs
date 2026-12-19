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
    private long _hotbarRevision;
    private ItemPointerOverlay? _pointerOverlay;
    private StackSplitDialog _splitDialog = null!;
    private PopupMenu _abilityChooser = null!;
    private HotbarAssignmentRequest? _pendingAssignment;
    private ItemEntity? _pendingSource;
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
    private readonly InventoryPanePresenter _inventoryPresentation = new();
    private EquipmentSnapshot? _equipmentSnapshot;
    private readonly Action<ClickableIcon, InputEvent> _cellInput;
    private readonly Action<Control?> _updateFeedback;
    private readonly Action<ClickableIcon> _cellExiting;
    private readonly Func<ClickableIcon, Variant> _dragRequested;
    private readonly Func<ClickableIcon, Variant, bool> _dropValidated;
    private readonly Action<ClickableIcon, Variant> _dropRequested;
    internal bool IsCarrying => _interaction?.IsCarrying == true;

    public InventoryMenu()
    {
        _cellInput = OnCellInput;
        _updateFeedback = UpdateFeedback;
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
        if (_equipmentView != null) _equipmentView.RuntimeHotbar = controller;
        _interaction?.BindHotbar(controller);
        _hotbarRevision = controller.Revision;
        controller.Changed += OnHotbarChanged;
        foreach (var icon in view.Icons) RegisterCell(icon);
    }

    private void OnHotbarChanged()
    {
        if (_hotbar == null || _hotbarRevision == _hotbar.Revision) return;
        _hotbarRevision = _hotbar.Revision;
        OnViewChanging();
    }

    internal void UnbindHotbar()
    {
        CancelInteraction();
        if (_hotbar != null) _hotbar.Changed -= OnHotbarChanged;
        _hotbar = null;
        if (_equipmentView != null) _equipmentView.RuntimeHotbar = null;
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
            _interaction.ChooseAbility = ChooseAbility;
            _interaction.EquipConsumable = EquipConsumable;
            _interaction.PlacementCompleted = result =>
            {
                if (result is not (TransferResult.Success or TransferResult.Pending)) _viewState.ClearPendingPlacement();
            };
        }
    }

    private void ChooseAbility(ItemEntity source, HotbarAssignmentRequest assignment)
    {
        _pendingAssignment = assignment;
        _pendingSource = source;
        _abilityChooser.Clear();
        for (var index = 0; index < source.AbilityCount; index++)
        {
            var entry = source.GetAbility(index);
            var ability = GameplayDataSystem.GameplayDefinitions.Current.AbilityDefinitions.GetById(entry.AbilityId);
            var text = $"{ability.DisplayName}    {entry.EnergyCost:0.##} energy    {entry.CooldownMs / 1000:0.##} s";
            if (ability.Icon?.IconTexture is { } icon) _abilityChooser.AddIconItem(icon, text, index);
            else _abilityChooser.AddItem(text, index);
        }
        _abilityChooser.AddSeparator();
        _abilityChooser.AddItem("Cancel", source.AbilityCount);
        _abilityChooser.Position = (Vector2I)GetViewport().GetMousePosition();
        _abilityChooser.Popup();
    }

    private void ConfirmAbility(long index)
    {
        if (_pendingSource == null || _pendingAssignment is not { } assignment ||
            (ulong)index >= (ulong)_pendingSource.AbilityCount) return;
        _hotbar?.Assign(assignment with { AbilityId = _pendingSource.GetAbility((int)index).AbilityId });
        _pendingSource = null;
        _pendingAssignment = null;
    }

    private TransferResult EquipConsumable(string id, long revision, bool commit)
    {
        if (_equipment == null || NetworkManager == null) return TransferResult.InvalidSession;
        if (_equipment.EquipmentSnapshot.Revision != revision) return TransferResult.StaleRevision;
        if (ItemHotbarPolicy.IsEquipped(_equipment, id)) return TransferResult.NoChange;
        if (_equipment.EquipmentSnapshot.FreeToolSlots <= 0) return TransferResult.CapacityExceeded;
        return commit ? NetworkManager.RequestConsumable(id, true, revision) : TransferResult.Success;
    }

    private TransferResult? PlaceVisual(ItemCellBinding source, ItemCellBinding target, bool commit)
    {
        if (target.Address < 0) return null;
        if (source.Address < 0)
        {
            if (commit && _viewState.CanArrange && target.Entity == null && target.VisualSlot is { } equipmentSlot)
                _viewState.ExpectPlacement(target.Revision, target.Address, equipmentSlot, source.Entity!.DefinitionId,
                    source.Entity.Count, source.Entity.Id);
            return null;
        }
        if (!_viewState.CanArrange || target.VisualSlot == null) return TransferResult.IncompatiblePlacement;
        if (_interaction!.Quantity < source.Entity!.Count)
        {
            if (commit && target.Entity == null)
                _viewState.ExpectPlacement(target.Revision, target.Address, target.VisualSlot.Value,
                    source.Entity.DefinitionId, _interaction.Quantity);
            return null;
        }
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
        _equipmentView.RenderConsumables(equipment.EquipmentSnapshot, inventory.InventorySnapshot);
        Subscribe();
        foreach (var cell in _inventoryView.Cells) RegisterCell(cell);
        foreach (var cell in _equipmentView.Cells) RegisterCell(cell);
        foreach (var cell in _equipmentView.ConsumableCells) RegisterCell(cell);
        foreach (var cell in _equipmentView.RuntimeCells) RegisterCell(cell);
        foreach (var cell in _equipmentView.AbilityCells) RegisterCell(cell);
        _equipmentView.RuntimeHotbar = _hotbar;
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
        BindStats();
        await yield();
        var snapshot = inventory.InventorySnapshot;
        await _inventoryPresentation.PrepareAsync(_inventoryView, snapshot, state, _visuals, yield);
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
        _abilityChooser = new PopupMenu { Name = "AbilityChooser" };
        AddChild(_abilityChooser);
        _abilityChooser.IdPressed += ConfirmAbility;
        _splitDialog = new StackSplitDialog { Name = "StackSplitDialog" };
        AddChild(_splitDialog);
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
        _equipmentView.ViewChanging += OnUserViewChanging;
        _inventoryView.ViewChanging += OnUserViewChanging;
        _inventoryView.CellsRemapping += OnCellsRemapping;
        _inventoryView.ViewChanged += RefreshView;
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        BindStats();
        _equipmentView.BindWeaponSettings(NetworkManager);
        _inventory!.Changed += RefreshInventory;
        _equipment!.Changed += RefreshEquipment;
        if (NetworkManager != null)
        {
            NetworkManager.WeaponGroupRequestFinished += RefreshGroups;
            NetworkManager.ItemFeedback += ItemTransferRejected;
        }
    }

    private void BindStats()
    {
        var ship = NetworkManager?.GameWorld?.LocalParticipant?.ControlledShip;
        _equipmentView.Stats.Bind(ReferenceEquals(ship?.EquipmentController, _equipment) ? ship : null);
    }

    private void RefreshGroups() { if (_equipment != null) RefreshEquipment(_equipment.EquipmentSnapshot); }

    internal void Suspend()
    {
        if (IsInstanceValid(_abilityChooser)) _abilityChooser.Hide();
        _pendingSource = null;
        _pendingAssignment = null;
        _equipmentView?.Stats.Bind(null);
        DismissTooltips();
        _viewState?.ClearPendingPlacement();
        SetInteraction(null, 0UL);
        UnbindHotbar();
        if (_subscribed)
        {
            _equipmentView?.BindWeaponSettings(null);
            if (NetworkManager != null)
            {
                NetworkManager.WeaponGroupRequestFinished -= RefreshGroups;
                NetworkManager.ItemFeedback -= ItemTransferRejected;
            }
            if (_inventory != null) _inventory.Changed -= RefreshInventory;
            if (_equipment != null) _equipment.Changed -= RefreshEquipment;
            _subscribed = false;
        }
        foreach (var cell in new List<ClickableIcon>(_cells)) UnregisterCell(cell);
        _inventoryView?.DismissPopups();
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
            _equipmentView.ViewChanging -= OnUserViewChanging;
            _inventoryView.ViewChanging -= OnUserViewChanging;
            _inventoryView.CellsRemapping -= OnCellsRemapping;
            _inventoryView.ViewChanged -= RefreshView;
            _inventoryView.Unbind();
        }
        _inventory = null;
        _equipment = null;
        _inventoryPresentation.Invalidate();
        _equipmentSnapshot = null;
    }

    private void RegisterCell(ClickableIcon cell)
    {
        if (_presentationOnly || !_cells.Add(cell)) return;
        cell.InputReceived += _cellInput;
        cell.Exiting += _cellExiting;
        cell.DragRequested = _dragRequested;
        cell.DropValidated = _dropValidated;
        cell.DropRequested = _dropRequested;
    }

    private void UnregisterCell(ClickableIcon cell)
    {
        if (!_cells.Remove(cell)) return;
        cell.InputReceived -= _cellInput;
        cell.Exiting -= _cellExiting;
        cell.DragRequested = null;
        cell.DropValidated = null;
        cell.DropRequested = null;
    }

    internal void DismissTooltips()
    {
        foreach (var cell in _cells) cell.DismissTooltip();
        _equipmentView?.Stats.DismissTooltips();
    }

    public override void _ExitTree() { Unbind(); base._ExitTree(); }
    private bool InventoryCurrent(InventorySnapshot snapshot) => _inventoryPresentation.IsCurrent(snapshot);

    private bool EquipmentCurrent(EquipmentSnapshot snapshot)
    {
        if (ReferenceEquals(_equipmentSnapshot, snapshot)) return true;
        if (_equipmentSnapshot == null || _equipmentSnapshot.Revision != snapshot.Revision ||
            !_equipmentSnapshot.WeaponGroupConfiguration.SameAs(snapshot.WeaponGroupConfiguration) ||
            !InventoryPanePresenter.SameItems(_equipmentSnapshot.Slots, snapshot.Slots)) return false;
        _equipmentSnapshot = snapshot;
        return true;
    }

    private void RefreshInventory(InventorySnapshot snapshot)
    {
        if (!InventoryCurrent(snapshot)) RenderInventory(snapshot);
    }

    private void RenderInventory(InventorySnapshot snapshot)
    {
        OnViewChanging();
        _inventoryPresentation.Invalidate();
        _inventoryPresentation.Render(_inventoryView, snapshot, _visuals);
        if (_equipment != null) _equipmentView.RenderConsumables(_equipment.EquipmentSnapshot, snapshot);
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
        if (_inventory != null) _equipmentView.RenderConsumables(snapshot, _inventory.InventorySnapshot);
    }
    private void RefreshView() => RenderInventory(_inventory!.InventorySnapshot);
    private void OnViewChanging()
    {
        if (_pendingAssignment is { } assignment &&
            (assignment.InventoryRevision != _inventory?.InventorySnapshot.Revision ||
             assignment.EquipmentRevision != _equipment?.EquipmentSnapshot.Revision ||
             assignment.HotbarRevision != _hotbar?.Revision))
        {
            _abilityChooser.Hide();
            _pendingSource = null;
            _pendingAssignment = null;
        }
        _mappingVersion++;
        CancelInteraction();
    }
    private void OnUserViewChanging() { _viewState.ClearPendingPlacement(); OnViewChanging(); }
    private void ItemTransferRejected(string _) => _viewState.ClearPendingPlacement();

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
        _pointerOverlay?.TrackTarget(_updateFeedback);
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
        RestoreSourceDisplay();
        _interaction?.Cancel();
        if (IsInstanceValid(_splitDialog)) _splitDialog.Cancel();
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
        if (_interaction == null || _splitDialog.Visible || @event is not InputEventMouseButton mouse || !mouse.Pressed) return;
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
        if (_interaction == null || _inventory == null || _equipment == null || _splitDialog.Visible ||
            @event is not InputEventMouseButton mouse || icon.Binding is not ItemCellBinding binding) return;
        if (mouse.Pressed && !binding.IsHotbar && !binding.IsShortcut && binding.Entity is { } stack && !IsCarrying)
        {
            var gesture = StackGesture.Classify(mouse, stack.Count);
            if (gesture == StackGestureAction.SplitDialog)
            {
                CancelInteraction();
                var inventoryRevision = _inventory.InventorySnapshot.Revision;
                var equipmentRevision = _equipment.EquipmentSnapshot.Revision;
                var mapping = _mappingVersion;
                _splitDialog.ShowFor(stack.Count, quantity =>
                {
                    if (_inventory?.InventorySnapshot.Revision != inventoryRevision ||
                        _equipment?.EquipmentSnapshot.Revision != equipmentRevision || _mappingVersion != mapping ||
                        !IsInstanceValid(icon) || !ReferenceEquals(icon.Binding, binding)) return;
                    PickUpQuantity(icon, binding, quantity);
                });
                icon.AcceptEvent();
                return;
            }
            if (gesture == StackGestureAction.PickHalf)
            {
                CancelInteraction();
                PickUpQuantity(icon, binding, StackGesture.Half(stack.Count));
                icon.AcceptEvent();
                return;
            }
        }
        if (mouse.ButtonIndex == MouseButton.Right)
        {
            if (mouse.Pressed)
            {
                CancelInteraction();
                if (!binding.IsShortcut && binding.ConsumableId is { Length: > 0 } id)
                    NetworkManager?.RequestConsumable(id, false, binding.Revision);
                else _interaction.Clear(binding);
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
        else _pointerOverlay?.TrackTarget(_updateFeedback);
        icon.AcceptEvent();
    }

    private void PickUpQuantity(ClickableIcon icon, ItemCellBinding binding, int quantity)
    {
        _interaction!.Click(binding, _inventory!.InventorySnapshot.Revision, _equipment!.EquipmentSnapshot.Revision, _mappingVersion, quantity);
        if (!IsCarrying) return;
        _sourceIcon = icon;
        _carriedTexture = icon.IconTexture;
        DismissTooltips();
        _pointerOverlay?.TrackTarget(_updateFeedback);
    }

    private void PreviewSourceDisplay()
    {
        if (!IsInstanceValid(_sourceIcon) || _interaction?.Source is not { Entity: { } source, Address: >= 0 } binding ||
            !ReferenceEquals(_sourceIcon!.Binding, binding)) return;
        _sourceIcon.SetDisplay(_sourceIcon.IconTexture,
            ItemDisplayFormatter.Create(source.DefinitionId, source.Count - _interaction.Quantity));
    }

    private void RestoreSourceDisplay()
    {
        if (IsInstanceValid(_sourceIcon) && _sourceIcon!.Binding is ItemCellBinding { Address: >= 0 } binding)
            _visuals?.Apply(_sourceIcon, binding.Entity);
    }

    private string? PreviewMass(IReadOnlyList<ItemEntity?> slots)
    {
        var ship = NetworkManager?.GameWorld?.LocalParticipant?.ControlledShip;
        if (ship == null || !ReferenceEquals(ship.EquipmentController, _equipment)) return null;
        var current = ship.ResolvedShipStats.Mass;
        var proposed = ship.ShipRuntime.PreviewEquipmentMass(ship.Definition, ship.EquipmentController, slots);
        return proposed.HasValue && proposed.Value != current
            ? ItemDisplayFormatter.FormatMassChange(current, proposed.Value) : null;
    }

    private void UpdateFeedback(Control? control)
    {
        RestoreHighlight(_hoverIcon);
        _hoverIcon = null;
        if (!IsCarrying || _pointerOverlay == null) return;
        if (_sourceIcon != null)
        {
            _sourceIcon.Modulate = new Color(1f, 0.85f, 0.4f);
        }
        var hovered = control as ClickableIcon;
        var target = hovered != null && _cells.Contains(hovered) ? hovered.Binding as ItemCellBinding : null;
        string? massChange = null;
        var result = target == null ? null : _interaction!.Validate(target, slots => massChange = PreviewMass(slots));
        if (!IsCarrying) { CancelInteraction(); return; }
        if (target != null && hovered != _sourceIcon)
        {
            _hoverIcon = hovered;
            hovered!.Modulate = result == TransferResult.Success ? new Color(0.5f, 0.85f, 1f) : new Color(1f, 0.6f, 0.4f);
        }
        var source = _interaction!.Source!;
        var feedback = result switch
        {
            null or TransferResult.IncompatiblePlacement when source.IsShortcut => "Choose a hotbar slot or right-click to cancel",
            TransferResult.Success when source.IsShortcut => "Assign to hotbar",
            TransferResult.Success when target!.RuntimeSlot != null => "Install runtime",
            TransferResult.Success when target!.IsConsumableCell => "Equip this consumable type",
            TransferResult.NoChange when target?.IsConsumableCell == true => "Already equipped",
            TransferResult.Success => target!.IsHotbar ? "Assign or move hotbar link" : "Place item",
            TransferResult.IncompatiblePlacement => "Item does not fit here",
            TransferResult.NoChange when target != null && ItemInteractionController.SameCell(source, target)
                => "Cancel placement",
            TransferResult.NoChange when target?.IsHotbar == true => source.IsHotbar
                ? "These slots already have the same assignment" : "Already assigned here",
            TransferResult.NoChange => "Stack is full",
            null => "Choose a slot - Right-click to cancel",
            _ => "Placement unavailable"
        };
        if (result == TransferResult.Success && massChange != null) feedback += "\n" + massChange;
        PreviewSourceDisplay();
        var prefix = source.ShortcutName != null ? source.ShortcutName + "  ·  " :
            source.Entity == null ? "" : $"{_interaction.Quantity} x {source.Entity.ItemDefinition.DisplayName}: ";
        _pointerOverlay.UpdateDisplay(_carriedTexture, prefix + feedback, !_nativeDrag, result == TransferResult.Success);
    }
}
