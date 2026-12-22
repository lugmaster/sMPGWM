using sMPGWM.Scripts.GameplayDataSystem;


using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using ClickableIcon = sMPGWM.Scripts.UtilitySystem.UiComponents.ClickableIcon;
using ItemGrid = sMPGWM.Scripts.UtilitySystem.UiComponents.ItemGrid;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class InventoryContainer : VBoxContainer
{
    private const int WeaponSortStart = 4;
    private static readonly string[] SortLabels = ["Name ascending", "Name descending", "Type", "Tier", "Type and Tier"];
    private InventoryViewState _viewState = null!;
    private LineEdit _search = null!;
    private TabBar _tabs = null!;
    private OptionButton _sort = null!;
    private MenuButton _weaponFilter = null!;
    private ItemGrid _grid = null!;
    internal IReadOnlyList<ClickableIcon> Cells => _grid.Cells;
    internal event Action<ClickableIcon>? CellCreated;
    internal event Action? ViewChanging;
    internal event Action? CellsRemapping;
    internal event Action? ViewChanged;
    internal Func<Variant, bool>? DropValidated { get; set; }
    internal Action<Variant>? DropRequested { get; set; }

    public override bool _CanDropData(Vector2 atPosition, Variant data) => DropValidated?.Invoke(data) == true;
    public override void _DropData(Vector2 atPosition, Variant data) => DropRequested?.Invoke(data);

    internal bool IsGridTarget(Control? control) => control == _grid || control is GridContainer && _grid.IsAncestorOf(control);

    internal bool IsToolbarControl(Control control) =>
        control == _tabs || _tabs.IsAncestorOf(control) ||
        GetNode<Control>("FilterToolbar").IsAncestorOf(control);

    internal void Bind(InventoryViewState state)
    {
        Unbind();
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
            popup.AddSeparator("Sort by", 101);
            for (var sort = 0; sort < SortLabels.Length; sort++)
                popup.AddRadioCheckItem(SortLabels[sort], WeaponSortStart + sort);
            SetSortTooltips(popup, WeaponSortStart);
            GetNode<Control>("FilterToolbar").AddChild(_weaponFilter);
        }
        _weaponFilter.GetPopup().IdPressed += OnWeaponFilterChanged;
        _sort.Clear();
        foreach (var label in SortLabels) _sort.AddItem(label);
        _sort.AddItem("Custom");
        SetSortTooltips(_sort.GetPopup(), 0);
        _sort.AllowReselect = true;
        _weaponFilter.CustomMinimumSize = _sort.GetCombinedMinimumSize();
        _search.Text = state.SearchText;
        _tabs.CurrentTab = state.SelectedTab;
        RefreshFilterControls();
        _search.TextChanged += OnSearchChanged;
        _tabs.TabChanged += OnTabChanged;
        _sort.ItemSelected += OnSortChanged;
    }

    private static void SetSortTooltips(PopupMenu popup, int firstId)
    {
        popup.SetItemTooltip(popup.GetItemIndex(firstId + (int)InventorySort.Type),
            "Group by item type and weapon archetype, then sort names A–Z.");
        popup.SetItemTooltip(popup.GetItemIndex(firstId + (int)InventorySort.TypeAndTier),
            "Group by item type and weapon archetype. Show highest tiers first, then names A–Z.");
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
        DismissPopups();
        _viewState = null!;
    }

    internal void DismissPopups()
    {
        _sort?.GetPopup().Hide();
        _weaponFilter?.GetPopup().Hide();
    }

    internal async Task PrepareAsync(InventorySnapshot snapshot, InventoryViewState state, ItemVisuals visuals,
        Func<Task> yield, Action<ClickableIcon, ItemCellBinding>? render = null)
    {
        if (!ReferenceEquals(_viewState, state)) Bind(state);
        var cells = InventoryProjection.Create(snapshot, state);
        RefreshFilterControls();
        await _grid.PrepareAsync(cells, render ?? ((icon, binding) => visuals.Apply(icon, binding.Entity)), yield);
    }

    internal void Render(InventorySnapshot snapshot, ItemVisuals visuals,
        Action<ClickableIcon, ItemCellBinding>? render = null)
    {
        var cells = InventoryProjection.Create(snapshot, _viewState);
        RefreshFilterControls();
        _grid.Render(cells, render ?? ((icon, binding) => visuals.Apply(icon, binding.Entity)));
    }

    internal bool NeedsPreparation(InventorySnapshot snapshot) => _grid.NeedsPreparation(InventoryProjection.Count(snapshot, _viewState));

    internal void SetGridInteractionEnabled(bool enabled)
    {
        _grid.MouseBehaviorRecursive = enabled ? MouseBehaviorRecursiveEnum.Inherited : MouseBehaviorRecursiveEnum.Disabled;
        _grid.FocusBehaviorRecursive = enabled ? FocusBehaviorRecursiveEnum.Inherited : FocusBehaviorRecursiveEnum.Disabled;
    }

    internal void Clear() => _grid.Render(Array.Empty<ItemCellBinding>(), (_, _) => { });

    private bool ValidateGridDrop(Variant data) => DropValidated?.Invoke(data) == true;
    private void DropIntoGrid(Variant data) => DropRequested?.Invoke(data);

    private void OnMappingChanging() => CellsRemapping?.Invoke();

    private void OnCellCreated(ClickableIcon cell) => CellCreated?.Invoke(cell);

    private void RefreshFilterControls()
    {
        var weapons = _viewState.SelectedCategoryId == "weapons";
        var searching = !string.IsNullOrWhiteSpace(_viewState.SearchText);
        _sort.Visible = !weapons;
        _sort.SetItemDisabled((int)InventorySort.Custom, _viewState.SelectedTab != 0);
        _sort.Disabled = searching;
        _sort.Select((int)_viewState.SelectedSort);
        _weaponFilter.Visible = weapons;
        var popup = _weaponFilter.GetPopup();
        for (var type = 0; type < WeaponSortStart; type++)
            popup.SetItemChecked(popup.GetItemIndex(type), _viewState.WeaponFilter == type);
        for (var sort = 0; sort < SortLabels.Length; sort++)
        {
            var index = popup.GetItemIndex(WeaponSortStart + sort);
            popup.SetItemChecked(index, _viewState.CategorySort == (InventorySort)sort);
            popup.SetItemDisabled(index, searching);
        }
        _weaponFilter.TooltipText = popup.GetItemText(popup.GetItemIndex(_viewState.WeaponFilter)) +
            "\n" + SortLabels[(int)_viewState.CategorySort];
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
        if (id < 0 || id >= WeaponSortStart + SortLabels.Length) return;
        ViewChanging?.Invoke();
        if (id < WeaponSortStart) _viewState.WeaponFilter = (int)id;
        else _viewState.CategorySort = (InventorySort)(id - WeaponSortStart);
        ViewChanged?.Invoke();
    }
    private void OnSortChanged(long index)
    {
        ViewChanging?.Invoke();
        _viewState.SelectedSort = (InventorySort)index;
        _viewState.SortRequested = _viewState.SelectedTab == 0;
        ViewChanged?.Invoke();
    }
}
