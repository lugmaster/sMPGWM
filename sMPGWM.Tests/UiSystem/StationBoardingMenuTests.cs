using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationBoardingMenuTests
{
    [Test]
    public void BoardingReusesCargoViewsWithoutEquipmentOrItemMutation()
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, "vulcan_mk1", 1);
        var before = inventory.InventorySnapshot;
        var menu = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn").Instantiate<StationBoardingMenu>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(menu);
        try
        {
            menu.Bind(inventory, "Trading Station");
            var station = menu.GetNode<InventoryContainer>("%StationInventory/InventoryContainer");
            var cargo = menu.GetNode<InventoryContainer>("%PlayerInventory/InventoryContainer");
            Assert.That(station.Cells.Count, Is.Zero);
            Assert.That(cargo.Cells.Count, Is.GreaterThan(0));
            Assert.That(menu.FindChildren("EquipmentSection", "", true, false).Count, Is.Zero);
            var cell = cargo.Cells[0];
            Assert.That(cell.TooltipText, Is.Not.Empty);
            Assert.That(cell.DragRequested, Is.Null);
            Assert.That(cell.DropRequested, Is.Null);
            cell._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true });
            cell.EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
            var search = cargo.GetNode<LineEdit>("FilterToolbar/LineEdit");
            search.Text = "no matching item";
            search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
            Assert.That(cargo.Cells.Count, Is.EqualTo(before.EmptyAddresses.Count));
            var closed = 0;
            menu.OnMenuClosed += () => closed++;
            menu.GetNode<Button>("%CloseButton").EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(closed, Is.EqualTo(1));
            Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        }
        finally { menu.Free(); }
    }
}
