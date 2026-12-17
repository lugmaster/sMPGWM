using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class ItemGridVirtualizationTests
{
    [Test]
    public void ScrollingReachesEveryLogicalSlotWithTheSameBoundedPool()
    {
        var grid = CreateGrid();
        try
        {
            var bindings = new int[4032];
            for (var index = 0; index < bindings.Length; index++) bindings[index] = index;
            grid.Render(bindings, (_, _) => { });
            Assert.That(grid.LogicalCount, Is.EqualTo(4032));
            Assert.That(grid.Cells.Count, Is.InRange(1, 128));
            var pool = new ClickableIcon[grid.Cells.Count];
            for (var index = 0; index < pool.Length; index++) pool[index] = grid.Cells[index];
            var reached = new bool[bindings.Length];
            var mappingChanges = 0;
            grid.MappingChanging += () => mappingChanges++;
            for (var logical = 0; logical < bindings.Length; logical += 8)
            {
                grid.ScrollToIndex(logical);
                foreach (var cell in grid.Cells)
                    if (cell.Visible && cell.Binding is int index) reached[index] = true;
                Assert.That(grid.Cells.Count, Is.EqualTo(pool.Length));
                for (var index = 0; index < pool.Length; index++) Assert.That(grid.Cells[index], Is.SameAs(pool[index]));
            }
            for (var index = 0; index < reached.Length; index++) Assert.That(reached[index], Is.True, $"Logical slot {index}");
            Assert.That(mappingChanges, Is.GreaterThan(0));
            Assert.That(grid.BindingAt(4031), Is.EqualTo(4031));
        }
        finally { grid.Free(); }
    }

    [Test]
    public void FilteringRetainsPoolAndClearsHiddenBindings()
    {
        var grid = CreateGrid();
        try
        {
            var bindings = new int[4032];
            grid.Render(bindings, (_, _) => { });
            var count = grid.Cells.Count;
            var first = grid.Cells[0];
            grid.ScrollToIndex(4000);
            grid.Render(new[] { 17, 29 }, (_, _) => { });
            Assert.That(grid.Cells.Count, Is.EqualTo(count));
            Assert.That(grid.Cells[0], Is.SameAs(first));
            Assert.That(grid.Cells[0].Binding, Is.EqualTo(17));
            Assert.That(grid.Cells[1].Binding, Is.EqualTo(29));
            for (var index = 2; index < count; index++)
            {
                Assert.That(grid.Cells[index].Visible, Is.False);
                Assert.That(grid.Cells[index].Binding, Is.Null);
            }
            grid.Render(bindings, (_, _) => { });
            Assert.That(grid.Cells.Count, Is.EqualTo(count));
            Assert.That(grid.Cells[0], Is.SameAs(first));
        }
        finally { grid.Free(); }
    }

    [Test]
    public void ClickPlacementSurvivesScrollingToTheEndOfFourThousandItems()
    {
        using var inventory = new InventoryController();
        using var equipment = new EquipmentController(inventory.ItemStore);
        using var transfers = new InventoryEquipmentTransferService(inventory, equipment);
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "ion_thruster", 4000), Is.EqualTo(InventoryResult.Success));
        var snapshot = inventory.InventorySnapshot;
        Assert.That(snapshot.Capacity, Is.EqualTo(4032));
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(canvas);
        try
        {
            canvas.BindInventory(inventory, equipment, transfers);
            canvas.SetNavigationEnabled(true);
            canvas.OpenMenu(UiWindowId.InventoryMenu);
            canvas.SetInventoryEditSession(transfers.OpenEditSession());
            var menu = canvas.GetNode<Control>("Root/MenuLayer/UiContainer/MenuHost/WindowScroll/WindowRow").GetChild<InventoryMenu>(0);
            var grid = menu.GetNode<ItemGrid>("%PlayerInventory/%InventoryContainer/%ItemGrid");
            var source = grid.Cells[0];
            var id = ((ItemCellBinding)source.Binding!).Entity!.Id;
            Click(source);
            Assert.That(menu.IsCarrying, Is.True);
            var pointer = canvas.GetNode<ItemPointerOverlay>("%ItemPointerOverlay");
            pointer.UpdateTarget(source);
            Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
            grid.ScrollToIndex(4031);
            Assert.That(menu.IsCarrying, Is.True, "Scrolling only remaps pooled controls, not logical item locations.");
            pointer.UpdateTarget(source);
            Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default), "The hovered control now represents a different slot.");
            ClickableIcon? destination = null;
            foreach (var cell in grid.Cells)
                if (cell.Binding is ItemCellBinding { VisualSlot: 4031 }) destination = cell;
            Assert.That(destination, Is.Not.Null);
            Click(destination!);
            Assert.That(menu.IsCarrying, Is.False);
            Assert.That(((ItemCellBinding)grid.BindingAt(4031)!).Entity!.Id, Is.EqualTo(id));
            Assert.That(inventory.InventorySnapshot, Is.SameAs(snapshot), "Custom visual placement must not mutate cargo storage.");
            Assert.That(snapshot.Occupied.Count, Is.EqualTo(4000));
        }
        finally { canvas.Free(); }
    }

    private static void Click(ClickableIcon cell)
    {
        using var press = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true };
        using var release = new InputEventMouseButton { ButtonIndex = MouseButton.Left };
        cell._GuiInput(press);
        cell._GuiInput(release);
    }

    private static ItemGrid CreateGrid()
    {
        var grid = GD.Load<PackedScene>("res://scenes/ui/base/item_grid.tscn").Instantiate<ItemGrid>();
        grid.Size = new Vector2(332, 236);
        grid.CustomMinimumSize = grid.Size;
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(grid);
        return grid;
    }
}
