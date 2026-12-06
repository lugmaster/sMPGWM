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
    private readonly List<ComponentView> _components = new();
    private RecipePresentation[] _presentations = Array.Empty<RecipePresentation>();
    private GameplayCatalogues? _presentationDefinitions;
    private HFlowContainer _inputs = null!;
    private VBoxContainer _output = null!;
    private ComponentView _outputComponent = null!;
    private Label _itemName = null!, _description = null!, _amountLabel = null!, _totals = null!;
    private TextureRect _itemIcon = null!;
    private Control _craftingTab = null!, _inventoryTab = null!, _inventoryHint = null!;
    private ItemGrid _cargoGrid = null!;
    private readonly Dictionary<string, long> _available = new(StringComparer.Ordinal);
    private NetworkManager? _network;
    private CurrencyAccount? _account;
    private IInventoryView? _inventory, _preparedInventory;
    private InventoryContainer _collection = null!, _cargo = null!;
    private Tree _recipes = null!;
    private LineEdit _search = null!;
    private HSlider _amount = null!;
    private ProgressBar _productionProgress = null!;
    private Button _craft = null!, _cancel = null!;
    private Label _feedback = null!, _production = null!, _outputAmount = null!;
    private ItemPointerOverlay _pointer = null!;
    private StationInventoryGestures _gestures = null!;
    private PackedScene _componentScene = null!;
    private CraftingRecipeDefinition? _recipe;
    private int _recipeIndex = -1;
    private bool _bound, _updatingAmount;
    private ItemEntity? _carried;
    private int _carryQuantity;
    private long _carryToken, _carryRevision, _carryCargoRevision;
    private long _splitToken, _splitRevision, _splitCargoRevision;
    private double _statusElapsed;
    private long _bindingGeneration;

    public override void _Ready()
    {
        _recipes = GetNode<Tree>("%Recipes");
        _search = GetNode<LineEdit>("%RecipeSearch");
        _search.TextChanged += FilterRecipes;
        _amount = GetNode<HSlider>("%AmountSlider");
        _craft = GetNode<Button>("%Craft");
        _cancel = GetNode<Button>("%Cancel");
        _feedback = GetNode<Label>("%Feedback");
        _production = GetNode<Label>("%ProductionStatus");
        _productionProgress = GetNode<ProgressBar>("%ProductionProgress");
        _collection = GetNode<InventoryContainer>("%Inventory/StationInventory/InventoryContainer");
        _cargo = GetNode<InventoryContainer>("%Inventory/PlayerInventory/InventoryContainer");
        _pointer = GetNode<ItemPointerOverlay>("Pointer");
        _gestures = new StationInventoryGestures(this, _collection, _cargo, _pointer, CancelCarry,
            CellInput, BeginDrag, CanDropOnCell, DropOnCell, ConfirmSplit);
        _inputs = GetNode<HFlowContainer>("%InputComponents");
        _output = GetNode<VBoxContainer>("%Output");
        _itemName = GetNode<Label>("%ItemName");
        _description = GetNode<Label>("%Description");
        _amountLabel = GetNode<Label>("%AmountLabel");
        _totals = GetNode<Label>("%Totals");
        _itemIcon = GetNode<TextureRect>("%ItemIcon");
        _craftingTab = GetNode<Control>("%Crafting");
        _inventoryTab = GetNode<Control>("%Inventory");
        _inventoryHint = GetNode<Control>("%InventoryHint");
        _cargoGrid = _cargo.GetNode<ItemGrid>("%ItemGrid");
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
        _cargoGrid.GuiInput += CargoPanelInput;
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
        PrepareRecipeDetails();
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
        PrepareRecipeDetails();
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
        _gestures?.ClearCells();
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Disabled;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Disabled;
    }

    private void BuildRecipes(long stationId)
    {
        _search.Text = "";
        _recipes.Clear();
        _recipe = null;
        _recipeIndex = -1;
        var root = _recipes.CreateItem();
        var groups = new Dictionary<string, TreeItem>(StringComparer.Ordinal);
        TreeItem? first = null;
        if (!_network!.GameWorld.TryGetSpaceStation(stationId, out var station)) return;
        foreach (var index in station.Definition.CraftingRecipeIndices)
        {
            var presentation = _presentations[index];
            var output = presentation.Output.Definition;
            var category = presentation.Category;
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
            entry.SetMetadata(0, index);
            first ??= entry;
        }
        first?.Select(0);
        if (first != null) SelectRecipe();
    }

    private void FilterRecipes(string text)
    {
        var root = _recipes.GetRoot();
        if (root == null) return;
        var query = text.Trim();
        for (var group = root.GetFirstChild(); group != null; group = group.GetNext())
        {
            var visible = false;
            for (var entry = group.GetFirstChild(); entry != null; entry = entry.GetNext())
            {
                entry.Visible = entry.GetText(0).Contains(query, StringComparison.OrdinalIgnoreCase);
                visible |= entry.Visible;
            }
            group.Visible = visible;
        }
    }

    private void SelectRecipe()
    {
        var selected = _recipes.GetSelected();
        if (selected == null || selected.GetMetadata(0).VariantType != Variant.Type.Int) return;
        _recipeIndex = selected.GetMetadata(0).AsInt32();
        _recipe = GameplayDefinitions.Current.CraftingRecipes.All[_recipeIndex];
        var presentation = _presentations[_recipeIndex];
        _itemName.Text = presentation.Output.Definition.DisplayName;
        _description.Text = presentation.Output.Definition.Description;
        _itemIcon.Texture = presentation.Output.Icon;
        for (var index = 0; index < _components.Count; index++)
        {
            var component = _components[index];
            component.Control.Visible = index < presentation.Inputs.Length;
            if (component.Control.Visible) component.Apply(presentation.Inputs[index]);
        }
        _outputComponent.Apply(presentation.Output);
        _amount.SetValueNoSignal(1);
        RefreshSelection();
    }

    private void PrepareRecipeDetails()
    {
        var definitions = GameplayDefinitions.Current;
        if (ReferenceEquals(definitions, _presentationDefinitions)) return;
        var recipes = definitions.CraftingRecipes.All;
        var presentations = new RecipePresentation[recipes.Count];
        var items = new Dictionary<string, ItemPresentation>(StringComparer.Ordinal);
        ItemPresentation Item(ItemDefinition definition)
        {
            if (items.TryGetValue(definition.Id, out var item)) return item;
            item = new ItemPresentation(definition, ItemIconResolver.Item(definition), ItemDisplayFormatter.Create(definition.Id, null).Tooltip);
            items.Add(definition.Id, item);
            return item;
        }
        var maximumInputs = 0;
        for (var index = 0; index < recipes.Count; index++)
        {
            var recipe = recipes[index];
            var inputs = new ItemPresentation[recipe.RequiredComponents.Count];
            for (var input = 0; input < inputs.Length; input++) inputs[input] = Item(recipe.ComponentDefinitions[input]);
            var output = Item(recipe.OutputDefinition);
            presentations[index] = new RecipePresentation(output, inputs, recipe.OutputCategory);
            maximumInputs = Math.Max(maximumInputs, inputs.Length);
        }
        while (_components.Count < maximumInputs)
        {
            var component = CreateComponent();
            component.Control.Hide();
            _inputs.AddChild(component.Control);
            _components.Add(component);
        }
        if (_outputComponent == null)
        {
            _outputComponent = CreateComponent();
            _output.AddChild(_outputComponent.Control);
            _outputAmount = _outputComponent.Amount;
        }
        _presentations = presentations;
        _presentationDefinitions = definitions;
    }

    private ComponentView CreateComponent()
    {
        var component = _componentScene.Instantiate<IconWithLabel>();
        component.LabelBelow = true;
        component.MouseFilter = MouseFilterEnum.Stop;
        var icon = component.GetNode<TextureRect>("Icon");
        icon.CustomMinimumSize = new Vector2(48, 48);
        var label = component.GetNode<Label>("Value");
        label.ClipText = false;
        return new ComponentView(component, icon, label);
    }

    internal sealed class ItemPresentation(ItemDefinition definition, Texture2D icon, string tooltip)
    {
        internal ItemDefinition Definition { get; } = definition;
        internal Texture2D Icon { get; } = icon;
        internal string Tooltip { get; } = tooltip;
    }

    internal sealed class RecipePresentation(ItemPresentation output, ItemPresentation[] inputs, ItemCategoryDefinition category)
    {
        internal ItemPresentation Output { get; } = output;
        internal ItemPresentation[] Inputs { get; } = inputs;
        internal ItemCategoryDefinition Category { get; } = category;
    }

    internal sealed class ComponentView(IconWithLabel control, TextureRect icon, Label amount)
    {
        internal IconWithLabel Control { get; } = control;
        internal Label Amount { get; } = amount;
        internal void Apply(ItemPresentation item)
        {
            Control.TooltipText = item.Tooltip;
            icon.Texture = item.Icon;
        }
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
        if (_gestures.SplitVisible) CancelCarry();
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
        var root = _recipes.GetRoot();
        if (root != null)
            for (var group = root.GetFirstChild(); group != null; group = group.GetNext())
                for (var entry = group.GetFirstChild(); entry != null; entry = entry.GetNext())
                {
                    var recipe = GameplayDefinitions.Current.CraftingRecipes.All[entry.GetMetadata(0).AsInt32()];
                    var available = true;
                    foreach (var component in recipe.RequiredComponents)
                        if (_available.GetValueOrDefault(component.ItemId) < component.Quantity) { available = false; break; }
                    if (available) entry.ClearCustomColor(0);
                    else entry.SetCustomColor(0, Colors.Gray);
                }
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
        var amount = Math.Max(1, (long)_amount.Value);
        _amountLabel.Text = $"Craft amount: {amount} / {(long)_amount.MaxValue}";
        _craft.Disabled = true;
        if (_recipe == null) return;
        for (var index = 0; index < _recipe.RequiredComponents.Count; index++)
        {
            var component = _recipe.RequiredComponents[index];
            _components[index].Amount.Text = $"{checked(component.Quantity * amount)} / {_available.GetValueOrDefault(component.ItemId)}";
        }
        try
        {
            var cost = checked(_recipe.CraftingFee * amount);
            var output = checked(_recipe.Output.Quantity * amount);
            _outputAmount.Text = "x" + output;
            _totals.Text = $"Fee: {cost} credits\nTime: {(_recipe.ProductionTime * amount).ToString("0.##", CultureInfo.InvariantCulture)} s";
            _craft.Disabled = _amount.MaxValue == 0 || _network?.CurrentCrafting == null || _network.CraftingPending ||
                _account == null || _account.Balance < cost;
            _craft.TooltipText = _account != null && _account.Balance < cost ? "Insufficient credits." : "";
        }
        catch (OverflowException)
        {
            _outputAmount.Text = "Amount too large";
            _totals.Text = "Amount exceeds supported totals.";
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
        if (view == null || view.ActiveRecipeIndex < 0)
        {
            _productionProgress.Value = 0;
            _productionProgress.TooltipText = "";
            _production.Text = "No production running.";
            return;
        }
        var recipe = GameplayDefinitions.Current.CraftingRecipes.All[view.ActiveRecipeIndex];
        var durationTicks = Math.Ceiling(recipe.ProductionTime * CraftingService.TicksPerSecond);
        var elapsed = Math.Max(0, (_network!.SynchronizationCoordinator?.CompletedTick ?? view.Tick) - view.Tick);
        var remainingTicks = Math.Clamp(view.RemainingTicks - elapsed, 0, durationTicks);
        _productionProgress.MaxValue = durationTicks;
        _productionProgress.Value = remainingTicks;
        _productionProgress.TooltipText = _presentations[view.ActiveRecipeIndex].Output.Definition.DisplayName;
        var remainingSeconds = remainingTicks / CraftingService.TicksPerSecond;
        _production.Text = $"{view.TotalExecutions} ({remainingSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s)";
    }

    private void SelectTab(long tab)
    {
        CancelCarry();
        _craftingTab.Visible = tab == 0;
        _inventoryTab.Visible = tab == 1;
        _inventoryHint.Visible = tab == 1;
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
        if (_bound) _gestures.Register(cell, collection, draggable: collection, droppable: !collection);
    }

    private bool CanDropOnCell(ClickableIcon target, Variant data) => CanDrop(data);
    private void DropOnCell(ClickableIcon target, Variant data) => Drop(data, target.Binding as ItemCellBinding);

    private void ConfirmSplit(ClickableIcon cell, bool collection, int quantity)
    {
        if (_network?.CurrentCrafting is not { } view || view.Token != _splitToken || view.Revision != _splitRevision ||
            _inventory?.InventorySnapshot.Revision != _splitCargoRevision || cell.Binding is not ItemCellBinding { Entity: { } item }) return;
        PickUp(cell, item, quantity);
    }

    private void CellInput(ClickableIcon cell, InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true } mouse || !_gestures.TryGetSide(cell, out var collection) || _gestures.SplitVisible) return;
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
            var view = _network?.CurrentCrafting;
            if (view == null || _network!.CraftingPending) return;
            _splitToken = view.Token;
            _splitRevision = view.Revision;
            _splitCargoRevision = _inventory?.InventorySnapshot.Revision ?? -1;
            _gestures.ShowSplit(cell, item.Count);
        }
        else if (gesture == StackGestureAction.PickHalf) PickUp(cell, item, StackGesture.Half(item.Count));
        else if (mouse.ButtonIndex == MouseButton.Left)
        {
            if (_gestures.Source == cell) CancelCarry();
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
        _gestures.Source = cell;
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
        if (_gestures.Source != cell || !CarryCurrent()) return default;
        var data = _gestures.BeginDrag(cell);
        _pointer.UpdateDisplay(cell.IconTexture, "Place in ship cargo", false);
        return data;
    }

    private bool CanDrop(Variant data) => _gestures.MatchesDrag(data) && CarryCurrent();

    private void Drop(Variant data) => Drop(data, null);

    private void Drop(Variant data, ItemCellBinding? target)
    {
        if (!CanDrop(data)) return;
        _gestures.Dropping = true;
        try { Submit(target); }
        finally { _gestures.Dropping = false; }
    }

    private void CargoPanelInput(InputEvent input)
    {
        if (!_gestures.NativeDrag && _carried != null && input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        { Submit(); _cargo.AcceptEvent(); }
    }

    private void CancelCarry()
    {
        _carried = null;
        _gestures?.Reset();
    }

    public override void _Input(InputEvent input) => _gestures.Input(input, _carried != null);

    public override void _Notification(int what) => _gestures?.Notification(what);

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
            _cargoGrid.GuiInput -= CargoPanelInput;
            _cargo.Unbind();
        }
    }
}
