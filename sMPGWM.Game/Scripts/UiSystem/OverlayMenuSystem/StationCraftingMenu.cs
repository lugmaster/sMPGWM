using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class StationCraftingMenu : VBoxContainer
{
    private static readonly InventorySnapshot EmptyCollection = new(0, new ItemEntity?[InventoryController.InitialCapacity]);
    private readonly InventoryViewState _collectionState = new();
    private readonly InventoryViewState _cargoState = new();
    private readonly InventoryPanePresenter _collectionPresentation = new();
    private readonly InventoryPanePresenter _cargoPresentation = new();
    private readonly ItemVisuals _visuals = new();
    private readonly Dictionary<ClickableIcon, bool> _cells = new();
    private readonly List<Label> _componentLabels = new();
    private readonly Dictionary<string, long> _available = new(StringComparer.Ordinal);
    private NetworkManager? _network;
    private CurrencyAccount? _account;
    private IInventoryView? _inventory, _preparedInventory;
    private InventoryContainer _collection = null!, _cargo = null!;
    private Tree _recipes = null!;
    private HSlider _amount = null!;
    private Button _craft = null!, _cancel = null!;
    private Label _feedback = null!, _production = null!, _outputAmount = null!;
    private ItemPointerOverlay _pointer = null!;
    private StackSplitDialog _split = null!;
    private PackedScene _componentScene = null!;
    private CraftingRecipeDefinition? _recipe;
    private int _recipeIndex = -1;
    private bool _bound, _updatingAmount, _nativeDrag, _dropping;
    private ItemEntity? _carried;
    private ClickableIcon? _sourceIcon;
    private int _carryQuantity;
    private long _carryToken, _carryRevision, _carryCargoRevision;
    private ulong _dragToken;
    private double _statusElapsed;
    private long _bindingGeneration;

    public override void _Ready()
    {
        _recipes = GetNode<Tree>("%Recipes");
        _amount = GetNode<HSlider>("%AmountSlider");
        _craft = GetNode<Button>("%Craft");
        _cancel = GetNode<Button>("%Cancel");
        _feedback = GetNode<Label>("%Feedback");
        _production = GetNode<Label>("%ProductionStatus");
        _collection = GetNode<InventoryContainer>("%Inventory/StationInventory/InventoryContainer");
        _cargo = GetNode<InventoryContainer>("%Inventory/PlayerInventory/InventoryContainer");
        _pointer = GetNode<ItemPointerOverlay>("Pointer");
        _split = new StackSplitDialog { Name = "StackSplitDialog" };
        AddChild(_split);
        _split.Canceled += CancelCarry;
        _split.CloseRequested += CancelCarry;
        _componentScene = GD.Load<PackedScene>("res://scenes/ui/base/icon_with_label.tscn");
        _collection.Bind(_collectionState);
        _cargo.Bind(_cargoState);
        _collection.CellCreated += RegisterCollection;
        _cargo.CellCreated += RegisterCargo;
        _collection.ViewChanging += CancelCarry;
        _cargo.ViewChanging += CancelCarry;
        _collection.CellsRemapping += CancelCarry;
        _cargo.CellsRemapping += CancelCarry;
        _collection.ViewChanged += RefreshCollectionView;
        _cargo.ViewChanged += RefreshCargoView;
        _recipes.ItemSelected += SelectRecipe;
        _amount.ValueChanged += AmountChanged;
        _craft.Pressed += Craft;
        _cancel.Pressed += CancelProduction;
        var tabs = GetNode<TabBar>("%Tabs");
        tabs.AddTab("Crafting");
        tabs.AddTab("Inventory");
        tabs.TabChanged += SelectTab;
        _cargo.DropValidated = CanDrop;
        _cargo.DropRequested = Drop;
        _cargo.GetNode<ItemGrid>("%ItemGrid").GuiInput += CargoPanelInput;
        SetProcess(false);
    }

    internal void Bind(IInventoryView inventory, string stationName, NetworkManager network, long stationId)
    {
        Unbind();
        _bound = true;
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        _inventory = inventory;
        _network = network;
        _account = network.GameWorld.LocalParticipant?.Account;
        _inventory.Changed += InventoryChanged;
        if (_account != null) _account.Changed += RefreshSelection;
        _network.CraftingChanged += RefreshCrafting;
        foreach (var cell in _collection.Cells) RegisterCollection(cell);
        foreach (var cell in _cargo.Cells) RegisterCargo(cell);
        GetNode<Label>("%Inventory/StationInventory/InventoryLabel").Text = stationName + " - Your items";
        GetNode<Label>("%Inventory/PlayerInventory/InventoryLabel").Text = "Ship Cargo";
        _collectionPresentation.Invalidate();
        _cargoPresentation.Invalidate();
        BuildRecipes(stationId);
        _network.OpenCrafting(stationId);
        RefreshCrafting();
        SetProcess(true);
    }

    internal async Task PrepareAsync(IInventoryView inventory, Func<Task> yield)
    {
        Unbind();
        _preparedInventory = inventory;
        var generation = _bindingGeneration;
        async Task Yield()
        {
            await yield();
            if (!IsInstanceValid(this) || generation != _bindingGeneration || IsQueuedForDeletion())
                throw new OperationCanceledException("Crafting presentation changed during preparation.");
        }
        await Yield();
        await _collectionPresentation.PrepareAsync(_collection, EmptyCollection, _collectionState, _visuals, Yield);
        do
        {
            await _cargoPresentation.PrepareAsync(_cargo, inventory.InventorySnapshot, _cargoState, _visuals, Yield);
            await Yield();
        } while (!_cargoPresentation.IsCurrent(inventory.InventorySnapshot));
    }

    internal bool RefreshPrepared()
    {
        if (_preparedInventory == null || _cargoPresentation.IsCurrent(_preparedInventory.InventorySnapshot)) return false;
        _cargoPresentation.Render(_cargo, _preparedInventory.InventorySnapshot, _visuals);
        return true;
    }

    internal void Unbind()
    {
        _bindingGeneration++;
        _bound = false;
        SetProcess(false);
        CancelCarry();
        if (_inventory != null) _inventory.Changed -= InventoryChanged;
        if (_account != null) _account.Changed -= RefreshSelection;
        if (_network != null)
        {
            _network.CraftingChanged -= RefreshCrafting;
            _network.CloseCrafting();
        }
        _inventory = null;
        _account = null;
        _network = null;
        _collection?.DismissPopups();
        _cargo?.DismissPopups();
        foreach (var cell in new List<ClickableIcon>(_cells.Keys)) Unregister(cell);
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
    }

    private void BuildRecipes(long stationId)
    {
        _recipes.Clear();
        _recipe = null;
        _recipeIndex = -1;
        var root = _recipes.CreateItem();
        var groups = new Dictionary<string, TreeItem>(StringComparer.Ordinal);
        TreeItem? first = null;
        var definitions = GameplayDefinitions.Current;
        if (!_network!.GameWorld.TryGetSpaceStation(stationId, out var station)) return;
        foreach (var id in station.Definition.CraftingRecipeIds)
        {
            var recipe = definitions.CraftingRecipes.GetById(id);
            var output = definitions.Items.GetById(recipe.Output.ItemId);
            var category = definitions.ItemCategories.GetById(output.CategoryId);
            if (!groups.TryGetValue(category.Id, out var group))
            {
                group = _recipes.CreateItem(root);
                group.SetText(0, category.DisplayName);
                group.SetIcon(0, ItemIconResolver.Category(category));
                group.SetIconMaxWidth(0, 24);
                group.SetSelectable(0, false);
                groups.Add(category.Id, group);
            }
            var entry = _recipes.CreateItem(group);
            entry.SetText(0, output.DisplayName);
            entry.SetIcon(0, ItemIconResolver.Category(category));
            entry.SetIconMaxWidth(0, 24);
            for (var index = 0; index < definitions.CraftingRecipes.All.Count; index++)
                if (definitions.CraftingRecipes.All[index].Id == id) { entry.SetMetadata(0, index); break; }
            first ??= entry;
        }
        first?.Select(0);
        if (first != null) SelectRecipe();
    }

    private void SelectRecipe()
    {
        var selected = _recipes.GetSelected();
        if (selected == null || selected.GetMetadata(0).VariantType != Variant.Type.Int) return;
        _recipeIndex = selected.GetMetadata(0).AsInt32();
        _recipe = GameplayDefinitions.Current.CraftingRecipes.All[_recipeIndex];
        var output = GameplayDefinitions.Current.Items.GetById(_recipe.Output.ItemId);
        GetNode<Label>("%ItemName").Text = output.DisplayName;
        GetNode<Label>("%Description").Text = output.Description;
        GetNode<TextureRect>("%ItemIcon").Texture = ItemIconResolver.Item(output);
        var inputs = GetNode<HFlowContainer>("%InputComponents");
        foreach (var child in inputs.GetChildren()) { inputs.RemoveChild(child); child.QueueFree(); }
        _componentLabels.Clear();
        foreach (var input in _recipe.RequiredComponents)
        {
            var definition = GameplayDefinitions.Current.Items.GetById(input.ItemId);
            var component = CreateComponent(definition);
            inputs.AddChild(component);
            _componentLabels.Add(component.GetNode<Label>("Value"));
        }
        var outputBox = GetNode<VBoxContainer>("%Output");
        while (outputBox.GetChildCount() > 1)
        {
            var child = outputBox.GetChild(1);
            outputBox.RemoveChild(child);
            child.QueueFree();
        }
        var outputComponent = CreateComponent(output);
        outputBox.AddChild(outputComponent);
        _outputAmount = outputComponent.GetNode<Label>("Value");
        _amount.SetValueNoSignal(1);
        RefreshSelection();
    }

    private IconWithLabel CreateComponent(ItemDefinition definition)
    {
        var component = _componentScene.Instantiate<IconWithLabel>();
        component.LabelBelow = true;
        component.TooltipText = definition.DisplayName + "\n" + definition.Description;
        component.GetNode<TextureRect>("Icon").Texture = ItemIconResolver.Item(definition);
        component.GetNode<TextureRect>("Icon").CustomMinimumSize = new Vector2(48, 48);
        var label = component.GetNode<Label>("Value");
        label.ClipText = false;
        return component;
    }

    private void InventoryChanged(InventorySnapshot snapshot)
    {
        if (_carried != null && !CarryCurrent()) CancelCarry();
        _cargoPresentation.Render(_cargo, snapshot, _visuals);
        RefreshSelection();
    }

    private void RefreshCrafting()
    {
        if (_carried != null && !CarryCurrent()) CancelCarry();
        if (_split.Visible) _split.Cancel();
        _collectionPresentation.Render(_collection, _network?.CurrentCrafting?.InventorySnapshot ?? EmptyCollection, _visuals);
        if (_inventory != null) _cargoPresentation.Render(_cargo, _inventory.InventorySnapshot, _visuals);
        _feedback.Text = _network?.CraftingFeedback ?? "";
        if (_network is { CraftingPending: false } && _network.CraftingFeedback != "Items collected.")
            _cargoState.ClearPendingPlacement();
        RefreshSelection();
        RefreshProduction();
    }

    private void RefreshSelection()
    {
        _available.Clear();
        if (_inventory != null)
            foreach (var item in _inventory.InventorySnapshot.Slots)
                if (item != null) _available[item.DefinitionId] = _available.GetValueOrDefault(item.DefinitionId) + item.Count;
        long maximum = 0;
        if (_recipe != null)
        {
            maximum = int.MaxValue;
            foreach (var component in _recipe.RequiredComponents)
                maximum = Math.Min(maximum, _available.GetValueOrDefault(component.ItemId) / component.Quantity);
        }
        _updatingAmount = true;
        _amount.MinValue = maximum > 0 ? 1 : 0;
        _amount.MaxValue = maximum;
        _amount.SetValueNoSignal(Math.Clamp(_amount.Value, _amount.MinValue, maximum));
        _amount.Editable = maximum > 0;
        _updatingAmount = false;
        UpdateAmount();
    }

    private void AmountChanged(double value)
    {
        if (!_updatingAmount) UpdateAmount();
    }

    private void UpdateAmount()
    {
        var amount = (long)_amount.Value;
        GetNode<Label>("%AmountLabel").Text = $"Craft amount: {amount} / {(long)_amount.MaxValue}";
        _craft.Disabled = true;
        if (_recipe == null) return;
        for (var index = 0; index < _recipe.RequiredComponents.Count; index++)
        {
            var component = _recipe.RequiredComponents[index];
            _componentLabels[index].Text = $"{checked(component.Quantity * amount)} / {_available.GetValueOrDefault(component.ItemId)}";
        }
        try
        {
            var cost = checked(_recipe.CraftingFee * amount);
            var output = checked(_recipe.Output.Quantity * amount);
            _outputAmount.Text = "x" + output;
            GetNode<Label>("%Totals").Text = $"Fee: {cost} credits\nTime: {(_recipe.ProductionTime * amount).ToString("0.##", CultureInfo.InvariantCulture)} s";
            _craft.Disabled = amount == 0 || _network?.CurrentCrafting == null || _network.CraftingPending ||
                _account == null || _account.Balance < cost;
            _craft.TooltipText = _account != null && _account.Balance < cost ? "Insufficient credits." : "";
        }
        catch (OverflowException)
        {
            _outputAmount.Text = "Amount too large";
            GetNode<Label>("%Totals").Text = "Amount exceeds supported totals.";
        }
    }

    private void Craft()
    {
        if (!_craft.Disabled && _recipeIndex >= 0) _network?.RequestCraft(_recipeIndex, (long)_amount.Value);
    }

    private void CancelProduction()
    {
        if (!_cancel.Disabled) _network?.RequestCancelCrafting();
    }

    public override void _Process(double delta)
    {
        _statusElapsed += delta;
        if (_statusElapsed < 0.25) return;
        _statusElapsed = 0;
        RefreshProduction();
    }

    private void RefreshProduction()
    {
        var view = _network?.CurrentCrafting;
        _cancel.Disabled = view == null || view.PendingExecutions == 0 || _network!.CraftingPending;
        if (view == null || view.ActiveRecipeIndex < 0) { _production.Text = "No production running."; return; }
        var recipe = GameplayDefinitions.Current.CraftingRecipes.All[view.ActiveRecipeIndex];
        var item = GameplayDefinitions.Current.Items.GetById(recipe.Output.ItemId);
        var elapsed = Math.Max(0, (_network!.SynchronizationCoordinator?.CompletedTick ?? view.Tick) - view.Tick);
        var remaining = Math.Max(0, view.RemainingTicks - elapsed) / (double)CraftingService.TicksPerSecond;
        _production.Text = $"Producing {item.DisplayName}: {remaining.ToString("0.0", CultureInfo.InvariantCulture)} s remaining | Queued: {view.PendingExecutions}";
    }

    private void SelectTab(long tab)
    {
        CancelCarry();
        GetNode<Control>("%Crafting").Visible = tab == 0;
        GetNode<Control>("%Inventory").Visible = tab == 1;
        GetNode<Control>("%InventoryHint").Visible = tab == 1;
    }

    private void RefreshCollectionView() { _collectionPresentation.Invalidate(); RefreshCrafting(); }
    private void RefreshCargoView()
    {
        _cargoPresentation.Invalidate();
        if (_inventory != null) _cargoPresentation.Render(_cargo, _inventory.InventorySnapshot, _visuals);
    }

    private void RegisterCollection(ClickableIcon cell) => Register(cell, true);
    private void RegisterCargo(ClickableIcon cell) => Register(cell, false);
    private void Register(ClickableIcon cell, bool collection)
    {
        if (!_bound || !_cells.TryAdd(cell, collection)) return;
        cell.InputReceived += CellInput;
        cell.Exiting += Unregister;
        if (collection) cell.DragRequested = BeginDrag;
        else
        {
            cell.DropValidated = (_, data) => CanDrop(data);
            cell.DropRequested = (target, data) => Drop(data, target.Binding as ItemCellBinding);
        }
    }

    private void Unregister(ClickableIcon cell)
    {
        if (!_cells.Remove(cell)) return;
        cell.InputReceived -= CellInput;
        cell.Exiting -= Unregister;
        cell.DragRequested = null;
        cell.DropValidated = null;
        cell.DropRequested = null;
        cell.DismissTooltip();
    }

    private void CellInput(ClickableIcon cell, InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true } mouse || !_cells.TryGetValue(cell, out var collection) || _split.Visible) return;
        if (mouse.ButtonIndex == MouseButton.Right && !mouse.ShiftPressed) { CancelCarry(); cell.AcceptEvent(); return; }
        if (!collection)
        {
            if (mouse.ButtonIndex == MouseButton.Left && _carried != null) Submit(cell.Binding as ItemCellBinding);
            return;
        }
        if (cell.Binding is not ItemCellBinding { Entity: { } item }) return;
        var gesture = StackGesture.Classify(mouse, item.Count);
        if (gesture == StackGestureAction.SplitDialog)
        {
            var binding = cell.Binding;
            var view = _network?.CurrentCrafting;
            if (view == null || _network!.CraftingPending) return;
            _split.ShowFor(item.Count, quantity =>
            {
                if (IsInstanceValid(cell) && ReferenceEquals(cell.Binding, binding) && _network?.CurrentCrafting?.Revision == view.Revision)
                    PickUp(cell, item, quantity);
            });
        }
        else if (gesture == StackGestureAction.PickHalf) PickUp(cell, item, StackGesture.Half(item.Count));
        else if (mouse.ButtonIndex == MouseButton.Left)
        {
            if (_sourceIcon == cell) CancelCarry();
            else if (PickUp(cell, item, item.Count) && gesture == StackGestureAction.TransferStack) Submit();
        }
        cell.AcceptEvent();
    }

    private bool PickUp(ClickableIcon cell, ItemEntity item, int quantity)
    {
        CancelCarry();
        if (_network?.CraftingPending != false || _network.CurrentCrafting is not { } view || _inventory == null) return false;
        _carried = item;
        _carryQuantity = quantity;
        _carryToken = view.Token;
        _carryRevision = view.Revision;
        _carryCargoRevision = _inventory.InventorySnapshot.Revision;
        _sourceIcon = cell;
        cell.DismissTooltip();
        _pointer.UpdateDisplay(cell.IconTexture, $"Pick up {quantity} x {item.ItemDefinition.DisplayName}: place in ship cargo", true);
        return true;
    }

    private bool CarryCurrent() => _carried != null && _network?.CraftingPending == false &&
        _network.CurrentCrafting is { } view && view.Token == _carryToken && view.Revision == _carryRevision &&
        _inventory?.InventorySnapshot.Revision == _carryCargoRevision;

    private void Submit(ItemCellBinding? target = null)
    {
        if (!CarryCurrent()) { CancelCarry(); return; }
        var item = _carried!;
        var quantity = _carryQuantity;
        CancelCarry();
        if (target is { Entity: null, VisualSlot: { } visualSlot })
            _cargoState.ExpectPlacement(_inventory!.InventorySnapshot.Revision, target.Address, visualSlot,
                item.DefinitionId, quantity, item.Count == quantity ? item.Id : null);
        if (!_network!.RequestCraftingPickup(item.Id, quantity, target?.Address ?? -1))
        {
            _cargoState.ClearPendingPlacement();
            _feedback.Text = "Pickup unavailable. Refresh the station inventory.";
        }
    }

    private Variant BeginDrag(ClickableIcon cell)
    {
        if (_sourceIcon != cell || !CarryCurrent()) return default;
        _nativeDrag = true;
        _dragToken = RuntimeIds.Next();
        _pointer.SetDragPreviewFor(cell, cell.IconTexture);
        _pointer.UpdateDisplay(cell.IconTexture, "Place in ship cargo", false);
        return _dragToken.ToString(CultureInfo.InvariantCulture);
    }

    private bool CanDrop(Variant data) => _nativeDrag && CarryCurrent() && data.VariantType == Variant.Type.String &&
        ulong.TryParse(data.AsString(), out var token) && token == _dragToken;

    private void Drop(Variant data) => Drop(data, null);

    private void Drop(Variant data, ItemCellBinding? target)
    {
        if (!CanDrop(data)) return;
        _dropping = true;
        try { Submit(target); }
        finally { _dropping = false; }
    }

    private void CargoPanelInput(InputEvent input)
    {
        if (!_nativeDrag && _carried != null && input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        { Submit(); _cargo.AcceptEvent(); }
    }

    private void CancelCarry()
    {
        _carried = null;
        _sourceIcon = null;
        _dragToken = 0;
        var cancelDrag = _nativeDrag && !_dropping && IsInsideTree();
        _nativeDrag = false;
        if (IsInstanceValid(_split) && _split.Visible) _split.Cancel();
        if (IsInstanceValid(_pointer)) _pointer.Clear();
        if (cancelDrag) GetViewport().GuiCancelDrag();
    }

    public override void _Input(InputEvent input)
    {
        if (_split.Visible || _carried == null || input is not InputEventMouseButton { Pressed: true } mouse) return;
        if (mouse.ButtonIndex == MouseButton.Right) { CancelCarry(); GetViewport().SetInputAsHandled(); }
        else if (mouse.ButtonIndex == MouseButton.Left)
        {
            var hovered = GetViewport().GuiGetHoveredControl();
            if (hovered == null || !_collection.IsAncestorOf(hovered) && !_cargo.IsAncestorOf(hovered) &&
                hovered != _collection && hovered != _cargo) CancelCarry();
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut || what == NotificationDragEnd)
            CancelCarry();
    }

    public override void _ExitTree()
    {
        Unbind();
        if (_collection != null)
        {
            _collection.CellCreated -= RegisterCollection;
            _collection.ViewChanging -= CancelCarry;
            _collection.CellsRemapping -= CancelCarry;
            _collection.ViewChanged -= RefreshCollectionView;
            _collection.Unbind();
        }
        if (_cargo != null)
        {
            _cargo.CellCreated -= RegisterCargo;
            _cargo.ViewChanging -= CancelCarry;
            _cargo.CellsRemapping -= CancelCarry;
            _cargo.ViewChanged -= RefreshCargoView;
            _cargo.GetNode<ItemGrid>("%ItemGrid").GuiInput -= CargoPanelInput;
            _cargo.Unbind();
        }
    }
}
