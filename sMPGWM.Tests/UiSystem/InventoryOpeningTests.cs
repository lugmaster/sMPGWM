using System.Diagnostics;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class InventoryOpeningTests
{
    [Test]
    public void UnbindingCargoDiscardsClosedInventoryBeforeAnotherOpen()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "hydrogen", 25),
            Is.EqualTo(InventoryResult.Success));
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment);
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var row = manager.GetNode<Control>("WindowScroll/WindowRow");
            var previous = row.GetChild<InventoryMenu>(0);
            Assert.That(previous.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer").Cells.Count,
                Is.EqualTo(inventory.Capacity));
            canvas.CloseMenu(UiWindowId.InventoryMenu);
            canvas.UnbindInventory();
            Assert.That(previous.IsQueuedForDeletion(), Is.True);
            Assert.That(row.GetChildCount(), Is.Zero);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var current = row.GetChild<InventoryMenu>(0);
            Assert.That(current, Is.Not.SameAs(previous));
            Assert.That(current.GetNode<ItemGrid>("%PlayerInventory/%InventoryContainer/%ItemGrid").Cells, Is.Empty);
            Assert.That(current.GetNode<EquipmentContainer>("%EquipmentSection/%EquipmentContainer").Cells, Is.Empty);
        }
        finally { canvas.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ClosingAllWindowsDismissesInventoryPopup(bool weapons)
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment);
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var menu = manager.GetNode<Control>("WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            var view = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
            if (weapons)
            {
                var tabs = view.GetNode<TabBar>("%CategoryTabs");
                for (var index = 1; index < tabs.TabCount; index++)
                    if (tabs.GetTabMetadata(index).AsString() == "weapons") tabs.CurrentTab = index;
            }
            var popup = weapons
                ? view.GetNode<MenuButton>("FilterToolbar/WeaponFilter").GetPopup()
                : view.GetNode<OptionButton>("FilterToolbar/SortSelector").GetPopup();
            popup.Popup();
            Assert.That(popup.Visible, Is.True);
            manager.CloseAll();
            Assert.That(menu.Visible, Is.False);
            Assert.That(popup.Visible, Is.False, "A retained inventory must not leave a separate popup window open.");
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            Assert.That(popup.Visible, Is.False);
        }
        finally { canvas.Free(); }
    }

    [Test]
    public void ReopeningReusesCellsAndRefreshesCargoWithoutHiddenSubscriptions()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        foreach (var item in GameplayDefinitions.Current.StartingInventories.GetById("development").Items)
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, item.ItemId, item.Quantity),
                Is.EqualTo(InventoryResult.Success));
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment, transfers);
            canvas.SetNavigationEnabled(true);
            var manager = canvas.GetNode<UiWindowManager>("Root/MenuLayer/UiContainer/MenuHost");
            var row = manager.GetNode<Control>("WindowScroll/WindowRow");
            var watch = Stopwatch.StartNew();
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            var firstOpenMs = watch.Elapsed.TotalMilliseconds;
            var menu = row.GetChild<InventoryMenu>(0);
            var view = menu.GetNode<InventoryContainer>("%PlayerInventory/%InventoryContainer");
            Assert.That(view.Cells.Count, Is.EqualTo(inventory.Capacity));
            var firstCell = view.Cells[0];
            var binding = (ItemCellBinding)firstCell.Binding!;
            canvas.SetInventoryEditSession(transfers.OpenEditSession());
            Assert.That(firstCell.DragRequested, Is.Not.Null);

            var reopenedMs = 0d;
            for (var iteration = 0; iteration < 3; iteration++)
            {
                canvas.CloseMenu(UiWindowId.InventoryMenu);
                Assert.That(menu.Visible, Is.False);
                Assert.That(firstCell.DragRequested, Is.Null);
                Assert.That(manager.HasBlockingWindow, Is.False);
                Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "hydrogen", 1),
                    Is.EqualTo(InventoryResult.Success));
                Assert.That(firstCell.Binding, Is.SameAs(binding), "Closed inventory must not render cargo changes.");
                watch.Restart();
                canvas.OpenMenu(UiWindowId.InventoryMenu);
                reopenedMs += watch.Elapsed.TotalMilliseconds;
                Assert.That(row.GetChild(0), Is.SameAs(menu));
                Assert.That(menu.Visible, Is.True);
                Assert.That(view.Cells[0], Is.SameAs(firstCell));
                binding = (ItemCellBinding)firstCell.Binding!;
                Assert.That(binding.Revision, Is.EqualTo(inventory.Revision));
                Assert.That(view.Cells.Count, Is.EqualTo(inventory.Capacity));
            }
            TestContext.Out.WriteLine($"Inventory opening: first={firstOpenMs:F3}ms; mean reopen={reopenedMs / 3:F3}ms.");
            var closed = 0;
            manager.WindowClosed += _ => closed++;
            menu.GetNode<Button>("%CloseButton").EmitSignal(Button.SignalName.Pressed);
            Assert.That(closed, Is.EqualTo(1), "Reopening must not duplicate close subscriptions.");
            Assert.That(menu.Visible, Is.False);
            canvas.SetNavigationEnabled(false);
            Assert.That(row.GetChildCount(), Is.Zero);
            Assert.That(menu.IsQueuedForDeletion(), Is.True);
        }
        finally { canvas.Free(); }
    }
}
