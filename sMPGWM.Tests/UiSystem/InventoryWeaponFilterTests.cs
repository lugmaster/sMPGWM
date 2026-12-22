using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
[Category("Godot")]
public sealed class InventoryWeaponFilterTests
{
    [TestCase(0)]
    [TestCase(1)]
    [TestCase((int)InventorySort.Type)]
    [TestCase((int)InventorySort.Tier)]
    [TestCase((int)InventorySort.TypeAndTier)]
    public void WeaponDropdownCombinesTypeAndSortAndRetainsSelection(int sort)
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "plasma_mk1", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "plasma_mk2", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "vulcan_mk1", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "hercules_mk1", 1);
        var before = inventory.InventorySnapshot;
        var state = new InventoryViewState { SelectedTab = 1 };
        while (state.SelectedCategoryId != "weapons") state.SelectedTab++;
        var weaponTab = state.SelectedTab;
        var view = GD.Load<PackedScene>("res://scenes/ui/base/inventory_container.tscn").Instantiate<InventoryContainer>();
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(view);
        try
        {
            view.Bind(state);
            view.Render(before, new ItemVisuals());
            var filter = view.GetNode<MenuButton>("FilterToolbar/WeaponFilter");
            var popup = filter.GetPopup();
            Assert.That(filter.Text, Is.EqualTo("Filter"));
            Assert.That(filter.Visible, Is.True);
            Assert.That(view.GetNode<OptionButton>("FilterToolbar/SortSelector").Visible, Is.False);
            Assert.That(VisibleDropdownCount(view), Is.EqualTo(1));
            popup.EmitSignal(PopupMenu.SignalName.IdPressed, 2L);
            popup.EmitSignal(PopupMenu.SignalName.IdPressed, 4L + sort);
            view.Render(before, new ItemVisuals());
            Assert.That(state.WeaponFilter, Is.EqualTo(2));
            Assert.That(state.CategorySort, Is.EqualTo((InventorySort)sort));
            for (var id = 0; id < 4; id++)
                Assert.That(popup.IsItemChecked(popup.GetItemIndex(id)), Is.EqualTo(id == 2));
            for (var id = 4; id < 9; id++)
                Assert.That(popup.IsItemChecked(popup.GetItemIndex(id)), Is.EqualTo(id == 4 + sort));
            Assert.That(view.Cells.Count, Is.EqualTo(before.EmptyAddresses.Count + 2));
            var first = (ItemCellBinding)view.Cells[0].Binding!;
            var second = (ItemCellBinding)view.Cells[1].Binding!;
            var ascending = state.CategorySort is InventorySort.NameAscending or InventorySort.Type;
            Assert.That(first.Entity!.DefinitionId, Is.EqualTo(ascending ? "plasma_mk1" : "plasma_mk2"));
            Assert.That(second.Entity!.ItemDefinition.CategoryId, Is.EqualTo("medium_weapon"));
            var tabs = view.GetNode<TabBar>("%CategoryTabs");
            tabs.CurrentTab = 0;
            view.Render(before, new ItemVisuals());
            Assert.That(filter.Visible, Is.False);
            Assert.That(view.GetNode<OptionButton>("FilterToolbar/SortSelector").Visible, Is.True);
            tabs.CurrentTab = weaponTab;
            view.Render(before, new ItemVisuals());
            view.Bind(state);
            view.Render(before, new ItemVisuals());
            Assert.That(state.WeaponFilter, Is.EqualTo(2));
            Assert.That(state.CategorySort, Is.EqualTo((InventorySort)sort));
            Assert.That(filter.GetPopup().IsItemChecked(popup.GetItemIndex(2)), Is.True);
            Assert.That(filter.GetPopup().IsItemChecked(popup.GetItemIndex(4 + sort)), Is.True);
            Assert.That(VisibleDropdownCount(view), Is.EqualTo(1));
            var notifications = 0;
            view.ViewChanged += () => notifications++;
            popup.EmitSignal(PopupMenu.SignalName.IdPressed, 1L);
            Assert.That(notifications, Is.EqualTo(1));
            Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        }
        finally
        {
            view.Free();
        }
    }

    [Test]
    public void SearchKeepsWeaponTypesAvailableAndOtherTabsKeepNormalSort()
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "hercules_mk1", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "hercules_mk2", 1);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "vulcan_mk1", 1);
        var before = inventory.InventorySnapshot;
        var state = new InventoryViewState { SelectedTab = 1 };
        while (state.SelectedCategoryId != "weapons") state.SelectedTab++;
        var view = GD.Load<PackedScene>("res://scenes/ui/base/inventory_container.tscn").Instantiate<InventoryContainer>();
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(view);
        try
        {
            view.Bind(state);
            view.Render(before, new ItemVisuals());
            var filter = view.GetNode<MenuButton>("FilterToolbar/WeaponFilter");
            var popup = filter.GetPopup();
            var search = view.GetNode<LineEdit>("FilterToolbar/LineEdit");
            search.Text = "Hercules Mk1";
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            view.Render(before, new ItemVisuals());
            Assert.That(state.SearchText, Is.EqualTo("Hercules Mk1"));
            Assert.That(filter.Disabled, Is.False);
            for (var id = 0; id < 4; id++)
                Assert.That(popup.IsItemDisabled(popup.GetItemIndex(id)), Is.False);
            Assert.That(popup.IsItemDisabled(popup.GetItemIndex(4)), Is.True);
            Assert.That(popup.IsItemDisabled(popup.GetItemIndex(5)), Is.True);
            popup.EmitSignal(PopupMenu.SignalName.IdPressed, 3L);
            view.Render(before, new ItemVisuals());
            Assert.That(state.WeaponFilter, Is.EqualTo(3));
            Assert.That(view.Cells.Count, Is.EqualTo(before.EmptyAddresses.Count + 1));
            Assert.That(((ItemCellBinding)view.Cells[0].Binding!).Entity!.DefinitionId, Is.EqualTo("hercules_mk1"));
            search.Text = "";
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            view.Render(before, new ItemVisuals());
            Assert.That(popup.IsItemDisabled(popup.GetItemIndex(4)), Is.False);
            Assert.That(popup.IsItemDisabled(popup.GetItemIndex(5)), Is.False);
            Assert.That(view.Cells.Count, Is.EqualTo(before.EmptyAddresses.Count + 2));
            view.GetNode<TabBar>("%CategoryTabs").CurrentTab = 1;
            view.Render(before, new ItemVisuals());
            var sort = view.GetNode<OptionButton>("FilterToolbar/SortSelector");
            Assert.That(filter.Visible, Is.False);
            Assert.That(sort.Visible, Is.True);
            Assert.That(sort.Disabled, Is.False);
            Assert.That(VisibleDropdownCount(view), Is.EqualTo(1));
            sort.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            Assert.That(state.CategorySort, Is.EqualTo(InventorySort.NameDescending));
            Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        }
        finally
        {
            view.Free();
        }
    }

    private static int VisibleDropdownCount(InventoryContainer view)
    {
        var count = 0;
        foreach (var child in view.GetNode("FilterToolbar").GetChildren())
            if (child is Control { Visible: true } && child is OptionButton or MenuButton) count++;
        return count;
    }
}
