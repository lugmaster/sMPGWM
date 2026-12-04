using sMPGWM.Scripts.GameplayDataSystem;


using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using ClickableIcon = sMPGWM.Scripts.UtilitySystem.UiComponents.ClickableIcon;
using ItemGrid = sMPGWM.Scripts.UtilitySystem.UiComponents.ItemGrid;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class InventoryContainer : VBoxContainer
{
    private InventoryViewState _viewState = null!;
    private LineEdit _search = null!;
    private TabBar _tabs = null!;
    private OptionButton _sort = null!;
    private MenuButton _weaponFilter = null!;
    private ItemGrid _grid = null!;
    private bool _offers;
    internal IReadOnlyList<ClickableIcon> Cells => _grid.Cells;
    internal event Action<ClickableIcon>? CellCreated;
    internal event Action? ViewChanging;
    internal event Action? CellsRemapping;
    internal event Action? ViewChanged;
    internal Func<Variant, bool>? DropValidated { get; set; }
    internal Action<Variant>? DropRequested { get; set; }

    public override bool _CanDropData(Vector2 atPosition, Variant data) => DropValidated?.Invoke(data) == true;
    public override void _DropData(Vector2 atPosition, Variant data) => DropRequested?.Invoke(data);

    internal bool IsToolbarControl(Control control) =>
        control == _tabs || _tabs.IsAncestorOf(control) ||
        GetNode<Control>("FilterToolbar").IsAncestorOf(control);

    internal void Bind(InventoryViewState state, bool offers = false)
    {
        Unbind();
        _offers = offers;
        if (offers && state.AllSort == 2) state.AllSort = 0;
        _viewState = state;
        _search = GetNode<LineEdit>("FilterToolbar/LineEdit");
        _sort = GetNode<OptionButton>("FilterToolbar/SortSelector");
        _tabs = GetNode<TabBar>("%CategoryTabs");
        _grid = GetNode<ItemGrid>("%ItemGrid");
        _grid.DropValidated = ValidateGridDrop;
        _grid.DropRequested = DropIntoGrid;
        _grid.CellCreated += OnCellCreated;
        _grid.MappingChanging += OnMappingChanging;
        _tabs.ClearTabs();
        _tabs.AddTab("All");
        foreach (var category in GameplayDefinitions.Current.ItemTabs.All)
        {
            _tabs.AddTab("", category.Icon!.IconTexture);
            var index = _tabs.TabCount - 1;
            _tabs.SetTabMetadata(index, category.Id);
            _tabs.SetTabTooltip(index, category.DisplayName);
            _tabs.SetTabIconMaxWidth(index, 14);
        }
        state.SelectedTab = Math.Clamp(state.SelectedTab, 0, _tabs.TabCount - 1);
        _weaponFilter = GetNodeOrNull<MenuButton>("FilterToolbar/WeaponFilter");
        if (_weaponFilter == null)
        {
            _weaponFilter = new MenuButton { Name = "WeaponFilter", Text = "Filter", Flat = false };
            var popup = _weaponFilter.GetPopup();
            popup.AddSeparator("Weapon type", 100);
            popup.AddRadioCheckItem("All weapons", 0);
            popup.AddRadioCheckItem("Light weapons", 1);
            popup.AddRadioCheckItem("Medium weapons", 2);
            popup.AddRadioCheckItem("Heavy weapons", 3);
            popup.AddSeparator("Sort by name", 101);
            popup.AddRadioCheckItem("Ascending", 4);
            popup.AddRadioCheckItem("Descending", 5);
            GetNode<Control>("FilterToolbar").AddChild(_weaponFilter);
        }
        _weaponFilter.GetPopup().IdPressed += OnWeaponFilterChanged;
        _sort.Clear();
        _sort.AddItem("Name ascending");
        _sort.AddItem("Name descending");
        _sort.AddItem("Custom");
        _sort.AllowReselect = true;
        _search.Text = state.SearchText;
        _tabs.CurrentTab = state.SelectedTab;
        RefreshFilterControls();
        _search.TextChanged += OnSearchChanged;
        _tabs.TabChanged += OnTabChanged;
        _sort.ItemSelected += OnSortChanged;
    }

    internal void Unbind()
    {
        if (_viewState == null) return;
        _grid.CellCreated -= OnCellCreated;
        _grid.MappingChanging -= OnMappingChanging;
        _grid.DropValidated = null;
        _grid.DropRequested = null;
        DropValidated = null;
        DropRequested = null;
        _search.TextChanged -= OnSearchChanged;
        _tabs.TabChanged -= OnTabChanged;
        _sort.ItemSelected -= OnSortChanged;
        _weaponFilter.GetPopup().IdPressed -= OnWeaponFilterChanged;
        _sort.GetPopup().Hide();
        _weaponFilter.GetPopup().Hide();
        _viewState = null!;
    }

    internal async Task PrepareAsync(InventorySnapshot snapshot, InventoryViewState state, ItemVisuals visuals,
        Func<Task> yield)
    {
        if (!ReferenceEquals(_viewState, state)) Bind(state);
        RefreshFilterControls();
        var cells = InventoryProjection.Create(snapshot, state);
        await _grid.PrepareAsync(cells, (icon, binding) => visuals.Apply(icon, binding.Entity), yield);
    }

    internal void Render(InventorySnapshot snapshot, ItemVisuals visuals,
        Action<ClickableIcon, ItemCellBinding>? customise = null)
    {
        RefreshFilterControls();
        var cells = InventoryProjection.Create(snapshot, _viewState);
        _grid.Render(cells, (icon, binding) =>
        {
            visuals.Apply(icon, binding.Entity);
            customise?.Invoke(icon, binding);
        });
    }

    internal void RenderOffers(TraderView view, ItemVisuals visuals)
    {
        RefreshFilterControls();
        var policy = GameplayDefinitions.Current.TradingPolicy;
        var definitions = GameplayDefinitions.Current.Items.All;
        _grid.Render(VendorOfferProjection.Create(view, _viewState), (icon, binding) =>
        {
            var definition = (ResourceItemDefinition)definitions[binding.DefinitionIndex];
            visuals.ApplyDefinition(icon, definition.Id, binding.Quantity, "", binding.Quantity > 0);
            var display = ItemDisplayFormatter.Create(definition.Id, binding.Quantity);
            var purchase = ResourcePricing.PurchaseUnitPrice(definition, policy);
            var sale = ResourcePricing.SaleUnitPrice(definition, policy);
            icon.SetDisplay(ItemIconResolver.Item(definition), display with
            {
                Tooltip = display.Tooltip + $"\nBuy: {purchase} credits each\nSell: {sale} credits each" +
                    (binding.Quantity == 0 ? "\nSold out; this resource can still be sold here." : "")
            });
        });
    }

    internal void ClearOffers() => _grid.Render(Array.Empty<VendorOfferBinding>(), (_, _) => { });

    private bool ValidateGridDrop(Variant data) => DropValidated?.Invoke(data) == true;
    private void DropIntoGrid(Variant data) => DropRequested?.Invoke(data);

    private void OnMappingChanging() => CellsRemapping?.Invoke();

    private void OnCellCreated(ClickableIcon cell) => CellCreated?.Invoke(cell);

    private void RefreshFilterControls()
    {
        var weapons = _viewState.SelectedCategoryId == "weapons";
        var searching = !string.IsNullOrWhiteSpace(_viewState.SearchText);
        _sort.Visible = !weapons;
        _sort.SetItemDisabled(2, _offers || _viewState.SelectedTab != 0);
        _sort.Disabled = searching;
        _sort.Select(_viewState.SelectedSort);
        _weaponFilter.Visible = weapons;
        var popup = _weaponFilter.GetPopup();
        for (var type = 0; type < 4; type++)
            popup.SetItemChecked(popup.GetItemIndex(type), _viewState.WeaponFilter == type);
        for (var sort = 0; sort < 2; sort++)
        {
            var index = popup.GetItemIndex(sort + 4);
            popup.SetItemChecked(index, _viewState.CategorySort == sort);
            popup.SetItemDisabled(index, searching);
        }
        _weaponFilter.TooltipText = popup.GetItemText(popup.GetItemIndex(_viewState.WeaponFilter)) +
            (_viewState.CategorySort == 1 ? "; name descending" : "; name ascending");
    }

    public override void _ExitTree() => Unbind();

    private void OnSearchChanged(string text) { ViewChanging?.Invoke(); _viewState.SearchText = text; ViewChanged?.Invoke(); }
    private void OnTabChanged(long index)
    {
        ViewChanging?.Invoke();
        _viewState.SelectedTab = (int)index;
        ViewChanged?.Invoke();
        _grid.ScrollVertical = 0;
    }
    private void OnWeaponFilterChanged(long id)
    {
        if (id is < 0 or > 5) return;
        ViewChanging?.Invoke();
        if (id < 4) _viewState.WeaponFilter = (int)id;
        else _viewState.CategorySort = (int)id - 4;
        ViewChanged?.Invoke();
    }
    private void OnSortChanged(long index)
    {
        if (_offers && index == 2) return;
        ViewChanging?.Invoke();
        _viewState.SelectedSort = (int)index;
        _viewState.SortRequested = !_offers && _viewState.SelectedTab == 0;
        ViewChanged?.Invoke();
    }
}
