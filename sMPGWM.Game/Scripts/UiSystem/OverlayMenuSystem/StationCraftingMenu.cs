using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
    private HFlowContainer _outputs = null!;
    private readonly List<ComponentView> _outputComponents = new();
    private Label _itemName = null!, _description = null!, _amountLabel = null!, _totals = null!;
    private HBoxContainer _queueItems = null!;
    private ScrollContainer _queueScroll = null!;
    private Label _queueLabel = null!;
    private Label _billOfMaterials = null!;
    private const int VisibleQueueBatches = 8;
    private readonly ComponentView[] _queueComponents = new ComponentView[VisibleQueueBatches];
    private Label _remainingQueue = null!;
    private InventorySnapshot? _plannedCargo, _plannedCollection;
    private long _plannedToken = -1;
    private int _plannedLimit = -1, _plannedRecipe = -1;
    private bool _plannedSubcomponents, _selectionDirty;
    private long _amountCost;
    private bool _amountValid;
    private readonly StringBuilder _materialText = new();
    private Control _craftingTab = null!, _inventoryTab = null!, _inventoryHint = null!;
    private TabBar _tabs = null!;
    private StationUpgradingMenu _upgrading = null!;
    private bool _hasCrafting;
    private ItemGrid _cargoGrid = null!;
    private readonly CraftingPlanner _planner = new();
    private CraftingDependencies? _dependencies;
    private CheckBox _craftSubcomponents = null!;
    private NetworkManager? _network;
    private CurrencyAccount? _account;
    private IInventoryView? _inventory, _preparedInventory;
    private InventoryContainer _collection = null!, _cargo = null!;
    private Tree _recipes = null!;
    private LineEdit _search = null!;
    private HSlider _amount = null!;
    private ProgressBar _productionProgress = null!;
    private Button _takeAll = null!;
    private Button _craft = null!, _cancel = null!, _cancelAll = null!;
    private Label _feedback = null!, _production = null!;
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
        _cancelAll = GetNode<Button>("%CancelAll");
        _takeAll = GetNode<Button>("%TakeAll");
        _takeAll.Pressed += TakeAll;
        _queueItems = GetNode<HBoxContainer>("%QueueItems");
        _queueScroll = GetNode<ScrollContainer>("Navigation/QueueScroll");
        _queueLabel = GetNode<Label>("%QueueLabel");
        _billOfMaterials = GetNode<Label>("%BillOfMaterials");
        _feedback = GetNode<Label>("%Feedback");
        _production = GetNode<Label>("%ProductionStatus");
        _productionProgress = GetNode<ProgressBar>("%ProductionProgress");
        _collection = GetNode<InventoryContainer>("%Inventory/StationInventory/InventoryContainer");
        _cargo = GetNode<InventoryContainer>("%Inventory/PlayerInventory/InventoryContainer");
        _pointer = GetNode<ItemPointerOverlay>("Pointer");
        _gestures = new StationInventoryGestures(this, _collection, _cargo, _pointer, CancelCarry,
            CellInput, BeginDrag, CanDropOnCell, DropOnCell, ConfirmSplit);
        _inputs = GetNode<HFlowContainer>("%InputComponents");
        _craftSubcomponents = GetNode<CheckBox>("%CraftSubcomponents");
        _craftSubcomponents.Toggled += SubcomponentsChanged;
        _outputs = GetNode<HFlowContainer>("%OutputComponents");
        _itemName = GetNode<Label>("%ItemName");
        _description = GetNode<Label>("%Description");
        _amountLabel = GetNode<Label>("%AmountLabel");
        _totals = GetNode<Label>("%Totals");
        _craftingTab = GetNode<Control>("%Crafting");
        _inventoryTab = GetNode<Control>("%Inventory");
        _inventoryHint = GetNode<Control>("%InventoryHint");
        _cargoGrid = _cargo.GetNode<ItemGrid>("%ItemGrid");
        _componentScene = GD.Load<PackedScene>("res://scenes/ui/base/icon_with_label.tscn");
        for (var index = 0; index < _queueComponents.Length; index++)
        {
            var component = CreateComponent();
            component.Control.Hide();
            component.Control.AddThemeConstantOverride("separation", 2);
            component.Control.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            component.Amount.CustomMinimumSize = new Vector2(24, 0);
            component.Amount.SizeFlagsHorizontal = SizeFlags.Fill;
            component.Amount.HorizontalAlignment = HorizontalAlignment.Center;
            _queueItems.AddChild(component.Control);
            _queueComponents[index] = component;
        }
        _remainingQueue = new Label { Name = "RemainingQueue", Visible = false };
        _queueItems.AddChild(_remainingQueue);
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
        _cancelAll.Pressed += CancelAllProduction;
        _tabs = GetNode<TabBar>("%Tabs");
        _upgrading = GetNode<StationUpgradingMenu>("%Upgrading");
        _tabs.TabChanged += SelectTab;
        _cargo.DropValidated = CanDrop;
        _cargo.DropRequested = Drop;
        _cargoGrid.GuiInput += CargoPanelInput;
        SetProcess(false);
    }

    internal void Bind(IInventoryView inventory, string stationName, NetworkManager network, long stationId)
    {
        Unbind();
        if (!network.GameWorld.TryGetSpaceStation(stationId, out var station)) return;
        MouseBehaviorRecursive = MouseBehaviorRecursiveEnum.Inherited;
        FocusBehaviorRecursive = FocusBehaviorRecursiveEnum.Inherited;
        _hasCrafting = station.Definition.CraftingRecipeIds.Count > 0;
        _tabs.ClearTabs();
        if (_hasCrafting)
        {
            _tabs.AddTab("Crafting");
            _tabs.AddTab("Inventory");
        }
        if (station.Definition.UpgradeEquipmentCategoryIds.Count > 0)
        {
            _tabs.AddTab("Upgrading");
            _upgrading.Bind(inventory, network, station);
        }
        _tabs.CurrentTab = 0;
        SelectTab(0);
        if (!_hasCrafting) return;
        _bound = true;
        _inventory = inventory;
        _network = network;
        _account = network.GameWorld.LocalParticipant?.Account;
        _inventory.Changed += InventoryChanged;
        if (_account != null) _account.Changed += RefreshAffordability;
        _network.CraftingChanged += RefreshCrafting;
        foreach (var cell in _collection.Cells) RegisterCollection(cell);
        foreach (var cell in _cargo.Cells) RegisterCargo(cell);
        _collection.GetNode<Label>("%InventoryLabel").Text = stationName + " - Your items";
        _cargo.GetNode<Label>("%InventoryLabel").Text = "Ship Cargo";
        _collectionPresentation.Invalidate();
        _cargoPresentation.Invalidate();
        PrepareRecipeDetails();
        BuildRecipes(stationId);
        _network.OpenCrafting(stationId);
        RefreshCrafting();
        RefreshSelection();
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
        _upgrading?.Unbind();
        _bindingGeneration++;
        _bound = false;
        _selectionDirty = false;
        _plannedCargo = _plannedCollection = null;
        _plannedToken = -1;
        _plannedLimit = _plannedRecipe = -1;
        SetProcess(false);
        CancelCarry();
        if (_inventory != null) _inventory.Changed -= InventoryChanged;
        if (_account != null) _account.Changed -= RefreshAffordability;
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
        _dependencies = null;
        _craftSubcomponents.SetPressedNoSignal(false);
        _craftSubcomponents.Hide();
        var root = _recipes.CreateItem();
        var groups = new Dictionary<string, TreeItem>(StringComparer.Ordinal);
        TreeItem? first = null;
        if (!_network!.GameWorld.TryGetSpaceStation(stationId, out var station)) return;
        _dependencies = station.Definition.CraftingDependencies;
        foreach (var index in station.Definition.CraftingRecipeIndices)
        {
            var presentation = _presentations[index];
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
            entry.SetText(0, presentation.Name);
            entry.SetTooltipText(0, presentation.Name);
            entry.SetIcon(0, presentation.Outputs[0].Icon);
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
                var presentation = _presentations[entry.GetMetadata(0).AsInt32()];
                entry.Visible = presentation.Matches(query);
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
        _itemName.Text = presentation.Name;
        _description.Text = _recipe.IsMultiOutput ? _recipe.Description : _recipe.OutputDefinition.Description;
        var hasSubcomponents = false;
        for (var index = 0; index < _components.Count; index++)
        {
            var component = _components[index];
            component.Control.Visible = index < presentation.Inputs.Length;
            component.RecipeIndex = -1;
            if (component.Control.Visible)
            {
                component.Apply(presentation.Inputs[index]);
                component.RecipeIndex = _dependencies?.GetRecipeIndex(presentation.Inputs[index].Definition.Id) ?? -1;
                hasSubcomponents |= component.RecipeIndex >= 0;
                component.Control.MouseDefaultCursorShape = component.RecipeIndex >= 0 ? CursorShape.PointingHand : CursorShape.Arrow;
                if (component.RecipeIndex >= 0) component.Control.TooltipText += "\nClick to view crafting recipe.";
            }
        }
        _craftSubcomponents.Visible = hasSubcomponents && !_recipe.IsMultiOutput;
        for (var index = 0; index < _outputComponents.Count; index++)
        {
            var component = _outputComponents[index];
            component.Control.Visible = index < presentation.Outputs.Length;
            if (component.Control.Visible) component.Apply(presentation.Outputs[index]);
        }
        _amount.SetValueNoSignal(1);
        _plannedRecipe = -1;
        RefreshSelection();
        RefreshCancellation();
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
        var maximumOutputs = 0;
        for (var index = 0; index < recipes.Count; index++)
        {
            var recipe = recipes[index];
            var inputs = new ItemPresentation[recipe.RequiredComponents.Count];
            for (var input = 0; input < inputs.Length; input++) inputs[input] = Item(recipe.ComponentDefinitions[input]);
            var outputs = new ItemPresentation[1 + recipe.AdditionalOutputs.Count];
            outputs[0] = Item(recipe.OutputDefinition);
            for (var i = 1; i < outputs.Length; i++) outputs[i] = Item(recipe.AdditionalOutputDefinitions[i - 1]);
            var name = recipe.IsMultiOutput ? recipe.DisplayName : recipe.OutputDefinition.DisplayName;
            presentations[index] = new RecipePresentation(name, outputs, inputs, recipe.OutputCategory);
            maximumInputs = Math.Max(maximumInputs, inputs.Length);
            maximumOutputs = Math.Max(maximumOutputs, outputs.Length);
        }
        while (_components.Count < maximumInputs)
        {
            var component = CreateComponent();
            component.Control.Hide();
            _inputs.AddChild(component.Control);
            _components.Add(component);
            component.Control.GuiInput += input => ComponentInput(component, input);
        }
        while (_outputComponents.Count < maximumOutputs)
        {
            var component = CreateComponent();
            component.Control.Hide();
            component.Amount.CustomMinimumSize = new Vector2(32, 0);
            _outputs.AddChild(component.Control);
            _outputComponents.Add(component);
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
        icon.CustomMinimumSize = new Vector2(32, 32);
        icon.MouseFilter = MouseFilterEnum.Ignore;
        var label = component.GetNode<Label>("Value");
        label.ClipText = false;
        label.MouseFilter = MouseFilterEnum.Ignore;
        return new ComponentView(component, icon, label);
    }

    internal sealed class ItemPresentation(ItemDefinition definition, Texture2D icon, string tooltip)
    {
        internal ItemDefinition Definition { get; } = definition;
        internal Texture2D Icon { get; } = icon;
        internal string Tooltip { get; } = tooltip;
    }

    internal sealed class RecipePresentation(string name, ItemPresentation[] outputs, ItemPresentation[] inputs,
        ItemCategoryDefinition category)
    {
        internal string Name { get; } = name;
        internal ItemPresentation[] Outputs { get; } = outputs;
        internal ItemPresentation[] Inputs { get; } = inputs;
        internal ItemCategoryDefinition Category { get; } = category;

        internal bool Matches(string query)
        {
            if (Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
            if (Outputs.Length > 1)
                foreach (var output in Outputs)
                    if (output.Definition.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    internal sealed class ComponentView(IconWithLabel control, TextureRect icon, Label amount)
    {
        internal IconWithLabel Control { get; } = control;
        internal Label Amount { get; } = amount;
        internal int RecipeIndex { get; set; } = -1;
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
        _selectionDirty = true;
    }

    private void RefreshCrafting()
    {
        _takeAll.Disabled = _network?.CurrentCrafting == null || _network.CraftingPending;
        if (_carried != null && !CarryCurrent()) CancelCarry();
        if (_gestures.SplitVisible) CancelCarry();
        _collectionPresentation.Render(_collection, _network?.CurrentCrafting?.InventorySnapshot ?? EmptyCollection, _visuals);
        if (_inventory != null) _cargoPresentation.Render(_cargo, _inventory.InventorySnapshot, _visuals);
        _feedback.Text = _network?.CraftingFeedback ?? "";
        if (_network is { CraftingPending: false } && !(_network.CraftingOutcome == CraftingCommandOutcome.Succeeded &&
            _network.CompletedCraftingAction is CraftingAction.Pickup or CraftingAction.PickupAll))
            _cargoState.ClearPendingPlacement();
        _selectionDirty = true;
        RefreshAffordability();
        RefreshQueue();
        RefreshProduction();
    }

    private void RefreshSelection()
    {
        _selectionDirty = false;
        var cargo = _inventory?.InventorySnapshot ?? EmptyCollection;
        var collection = _network?.CurrentCrafting?.InventorySnapshot ?? EmptyCollection;
        var limit = ExecutionLimit;
        var subcomponents = CraftSubcomponents;
        var token = _network?.CurrentCrafting?.Token ?? 0;
        var inventoryChanged = token != _plannedToken ||
            _plannedCargo == null || cargo.Revision != _plannedCargo.Revision || cargo.Capacity != _plannedCargo.Capacity ||
            _plannedCollection == null || collection.Revision != _plannedCollection.Revision || collection.Capacity != _plannedCollection.Capacity;
        var availabilityChanged = inventoryChanged || limit != _plannedLimit || subcomponents != _plannedSubcomponents;
        if (inventoryChanged)
        {
            _planner.SetInventory(cargo.Slots, collection.Slots);
            _plannedCargo = cargo;
            _plannedCollection = collection;
            _plannedToken = token;
        }
        if (availabilityChanged)
        {
            var root = _recipes.GetRoot();
            if (root != null && _dependencies != null)
                for (var group = root.GetFirstChild(); group != null; group = group.GetNext())
                    for (var entry = group.GetFirstChild(); entry != null; entry = entry.GetNext())
                    {
                        var recipe = GameplayDefinitions.Current.CraftingRecipes.All[entry.GetMetadata(0).AsInt32()];
                        var available = _planner.CanCraft(recipe, _dependencies, subcomponents, long.MaxValue, limit);
                        if (available) entry.ClearCustomColor(0);
                        else entry.SetCustomColor(0, Colors.Gray);
                    }
        }
        var selectionChanged = availabilityChanged || _plannedRecipe != _recipeIndex;
        _plannedLimit = limit;
        _plannedSubcomponents = subcomponents;
        _plannedRecipe = _recipeIndex;
        if (!selectionChanged) { RefreshAffordability(); return; }
        var maximum = _recipe != null && _dependencies != null
            ? _planner.GetMaximum(_recipe, _dependencies, subcomponents, long.MaxValue, limit) : 0;
        _updatingAmount = true;
        _amount.MinValue = maximum > 0 ? 1 : 0;
        _amount.MaxValue = maximum;
        _amount.SetValueNoSignal(Math.Clamp(_amount.Value, _amount.MinValue, maximum));
        _amount.Editable = maximum > 0;
        _updatingAmount = false;
        UpdateAmount();
    }

    private void RefreshAffordability()
    {
        _craft.Disabled = !_amountValid || _amount.MaxValue == 0 || _network?.CurrentCrafting == null ||
            _network.CraftingPending || _account == null || _account.Balance < _amountCost;
        _craft.TooltipText = _amountValid && _account != null && _account.Balance < _amountCost ? "Insufficient credits." : "";
    }

    private bool CraftSubcomponents => _craftSubcomponents.Visible && _craftSubcomponents.ButtonPressed;
    private int ExecutionLimit => (int)Math.Max(0, CraftingService.MaxQueuedExecutions - (_network?.CurrentCrafting?.TotalExecutions ?? 0));

    private void SubcomponentsChanged(bool enabled) => RefreshSelection();

    private void ComponentInput(ComponentView component, InputEvent input)
    {
        if (component.RecipeIndex < 0 || input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
        component.Control.AcceptEvent();
        _search.Text = "";
        FilterRecipes("");
        var root = _recipes.GetRoot();
        if (root == null) return;
        for (var group = root.GetFirstChild(); group != null; group = group.GetNext())
            for (var entry = group.GetFirstChild(); entry != null; entry = entry.GetNext())
                if (entry.GetMetadata(0).AsInt32() == component.RecipeIndex)
                {
                    group.Collapsed = false;
                    entry.Select(0);
                    _recipes.ScrollToItem(entry);
                    return;
                }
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
        _amountValid = false;
        if (_recipe == null) { _billOfMaterials.Text = ""; return; }
        try
        {
            _materialText.Clear();
            if (_dependencies != null)
                foreach (var component in _planner.GetBillOfMaterials(_recipe, _dependencies, CraftSubcomponents, (int)amount))
                {
                    if (_materialText.Length > 0) _materialText.Append('\n');
                    _materialText.Append(component.Quantity).Append(" x ")
                        .Append(GameplayDefinitions.Current.Items.GetById(component.ItemId).DisplayName);
                }
            _billOfMaterials.Text = _materialText.ToString();
            for (var index = 0; index < _recipe.RequiredComponents.Count; index++)
            {
                var component = _recipe.RequiredComponents[index];
                var available = _planner.GetAvailable(component.ItemId);
                var view = _components[index];
                var craftable = "";
                if (available == 0 && view.RecipeIndex >= 0 && _dependencies != null)
                {
                    var subrecipe = GameplayDefinitions.Current.CraftingRecipes.All[view.RecipeIndex];
                    var maximum = _planner.GetMaximum(subrecipe, _dependencies, true, long.MaxValue, ExecutionLimit);
                    craftable = $" ({checked(maximum * subrecipe.Output.Quantity)})";
                }
                view.Amount.Text = $"{checked(component.Quantity * amount)} / {available}{craftable}";
            }
            var cost = checked(_recipe.CraftingFee * amount);
            var seconds = _recipe.ProductionTime * amount;
            if (_dependencies != null && _planner.TryPlan(_recipe, _dependencies, CraftSubcomponents, (int)amount,
                    long.MaxValue, ExecutionLimit, out var plan) == CraftingResult.Success)
            {
                cost = plan!.TotalFee;
                seconds = (double)plan.TotalDurationTicks / CraftingService.TicksPerSecond;
            }
            _outputComponents[0].Amount.Text = "x" + checked(_recipe.Output.Quantity * amount);
            for (var i = 0; i < _recipe.AdditionalOutputs.Count; i++)
                _outputComponents[i + 1].Amount.Text = "x" + checked(_recipe.AdditionalOutputs[i].Quantity * amount);
            _totals.Text = $"Fee: {cost} credits\nTime: {seconds.ToString("0.##", CultureInfo.InvariantCulture)} s";
            _amountCost = cost;
            _amountValid = true;
            RefreshAffordability();
        }
        catch (OverflowException)
        {
            _billOfMaterials.Text = "Amount exceeds supported totals.";
            foreach (var output in _outputComponents) output.Amount.Text = "—";
            _totals.Text = "Amount exceeds supported totals.";
            RefreshAffordability();
        }
    }

    private void Craft()
    {
        if (_selectionDirty) RefreshSelection();
        if (!_craft.Disabled && _recipeIndex >= 0) _network?.RequestCraft(_recipeIndex, (long)_amount.Value, CraftSubcomponents);
    }

    private void CancelProduction()
    {
        if (CanCancelSelectedProduction()) _network!.RequestCancelCrafting(_recipeIndex);
    }

    private void CancelAllProduction()
    {
        if (!_cancelAll.Disabled) _network?.RequestCancelAllCrafting();
    }

    private bool CanCancelSelectedProduction()
    {
        if (_recipeIndex < 0 || _network is not { CraftingPending: false, CurrentCrafting: { } view }) return false;
        foreach (var entry in view.Queue)
            if (entry.RecipeIndex == _recipeIndex || entry.RequestedRecipeIndex == _recipeIndex) return true;
        return false;
    }

    private void RefreshCancellation()
    {
        _cancel.Disabled = !CanCancelSelectedProduction();
        _cancelAll.Disabled = _network is not { CraftingPending: false, CurrentCrafting.TotalExecutions: > 0 };
    }

    private void RefreshQueue()
    {
        var queue = _network?.CurrentCrafting?.Queue;
        var count = queue?.Length ?? 0;
        _queueLabel.Visible = count > 0;
        var remaining = Math.Max(0, count - _queueComponents.Length);
        _remainingQueue.Visible = remaining > 0;
        _remainingQueue.Text = remaining > 0 ? $"+{remaining} queued" : "";
        for (var index = 0; index < _queueComponents.Length; index++)
        {
            var component = _queueComponents[index];
            component.Control.Visible = index < count;
            if (index >= count) continue;
            var entry = queue![index];
            var presentation = _presentations[entry.RecipeIndex];
            var recipe = GameplayDefinitions.Current.CraftingRecipes.All[entry.RecipeIndex];
            component.Apply(presentation.Outputs[0]);
            _materialText.Clear().Append(index == 0 ? "Producing: " : "Queued: ");
            if (recipe.IsMultiOutput) _materialText.Append(presentation.Name).Append('\n');
            for (var i = 0; i < presentation.Outputs.Length; i++)
            {
                var output = i == 0 ? recipe.Output : recipe.AdditionalOutputs[i - 1];
                var quantity = output.Quantity <= long.MaxValue / entry.Remaining
                    ? (output.Quantity * entry.Remaining).ToString(CultureInfo.InvariantCulture) : "Amount too large";
                if (i == 0) component.Amount.Text = "x" + quantity;
                else _materialText.Append('\n');
                _materialText.Append(presentation.Outputs[i].Definition.DisplayName).Append(" x").Append(quantity);
            }
            component.Control.TooltipText = _materialText.ToString();
        }
        RefreshCancellation();
    }

    public override void _Process(double delta)
    {
        if (_selectionDirty) RefreshSelection();
        _statusElapsed += delta;
        if (_statusElapsed < 0.25) return;
        _statusElapsed = 0;
        RefreshProduction();
    }

    private void RefreshProduction()
    {
        var view = _network?.CurrentCrafting;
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
        _productionProgress.TooltipText = _presentations[view.ActiveRecipeIndex].Name;
        var remainingSeconds = remainingTicks / CraftingService.TicksPerSecond;
        _production.Text = $"{view.TotalExecutions} ({remainingSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s)";
    }

    private void TakeAll()
    {
        CancelCarry();
        if (!_takeAll.Disabled) _network?.RequestCraftingPickupAll();
    }

    private void SelectTab(long tab)
    {
        CancelCarry();
        var upgrading = !_hasCrafting || tab == 2;
        _craftingTab.Visible = _hasCrafting && tab == 0;
        _inventoryTab.Visible = _hasCrafting && tab == 1;
        _takeAll.Visible = _inventoryHint.Visible = _inventoryTab.Visible;
        _feedback.Visible = !upgrading;
        _queueScroll.Visible = !upgrading;
        _upgrading.Visible = upgrading;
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

    private bool CanDropOnCell(ClickableIcon target, Variant data) =>
        CanDrop(data) && target.Binding is ItemCellBinding binding && Fits(binding);

    private bool Fits(ItemCellBinding? target) =>
        target?.Entity is not { } item || _carried != null && item.ItemDefinition.CanStack &&
        item.DefinitionId == _carried.DefinitionId && _carryQuantity <= item.ItemDefinition.StackLimit - item.Count;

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
        _pointer.TrackTarget(UpdateCarryDisplay);
        return true;
    }

    private void UpdateCarryDisplay(Control? hovered)
    {
        if (_carried == null) return;
        var canDrop = _gestures.TryGetTarget(hovered, out var collection, out var target) && !collection &&
            CarryCurrent() && (target == null || target.Binding is ItemCellBinding binding && Fits(binding));
        var message = _gestures.NativeDrag ? "Place in ship cargo" :
            $"Pick up {_carryQuantity} x {_carried.ItemDefinition.DisplayName}: place in ship cargo";
        _pointer.UpdateDisplay(_gestures.Source?.IconTexture, message, !_gestures.NativeDrag, canDrop);
    }

    private bool CarryCurrent() => _carried != null && _network?.CraftingPending == false &&
        _network.CurrentCrafting is { } view && view.Token == _carryToken && view.Revision == _carryRevision &&
        _inventory?.InventorySnapshot.Revision == _carryCargoRevision;

    private void Submit(ItemCellBinding? target = null)
    {
        if (!CarryCurrent()) { CancelCarry(); return; }
        if (!Fits(target)) return;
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
        _pointer.TrackTarget(UpdateCarryDisplay);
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
