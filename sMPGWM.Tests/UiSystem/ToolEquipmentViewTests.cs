using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class ToolEquipmentViewTests
{
    [Test]
    public void SharedToolCapacityShowsBothLaserCellsAndEquippedConsumableTypes()
    {
        using var equipment = new EquipmentController();
        var view = GD.Load<PackedScene>("res://scenes/ui/base/equipment_container.tscn").Instantiate<EquipmentContainer>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(view);
        try
        {
            var slots = new ItemEntity?[equipment.Definitions.Count];
            var fixtureSlot = equipment.FindSlot("tool_fixture");
            var toolSlot = equipment.FindSlot("tool_1");
            slots[fixtureSlot] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("basic_tool_fixture"), 1);
            slots[toolSlot] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("mining_laser_mk1"), 1);
            using var inventory = new Scripts.InventorySystem.InventoryController();
            var snapshot = new EquipmentSnapshot(2, slots, WeaponGroupConfiguration.Empty, ["heal-mock-item"]);
            view.RenderConsumables(snapshot, inventory.InventorySnapshot);
            view.Render(equipment.Definitions, snapshot, new ItemVisuals());
            view.RenderGroups(equipment.Definitions, snapshot, null);
            Assert.That(view.GetTabCount(), Is.EqualTo(5));
            Assert.That(view.GetTabControl(4), Is.SameAs(view.Stats));
            Assert.That(view.GetNode("Weapons"), Is.TypeOf<FixtureEquipmentPanel>());
            Assert.That(view.GetNode("Tools"), Is.TypeOf<FixtureEquipmentPanel>());
            Assert.That(view.GetNode<Label>("Weapons/Capacity/Value").Text, Is.EqualTo("2/2"));
            Assert.That(view.GetNode<Label>("Tools/Capacity/Value").Text, Is.EqualTo("3/5"));
            Assert.That(view.Cells[toolSlot].Visible, Is.True);
            Assert.That(((ItemCellBinding)view.Cells[toolSlot].Binding!).SlotKey, Is.EqualTo("tool_1"));
            Assert.That(view.Cells[equipment.FindSlot("tool_1")].Visible, Is.True);
            Assert.That(view.Cells[equipment.FindSlot("tool_2")].Visible, Is.True);
            Assert.That(((ItemCellBinding)view.Cells[fixtureSlot].Binding!).SlotKey, Is.EqualTo("tool_fixture"));
            Assert.That(view.GetNode<VBoxContainer>("Tools/Groups").Visible, Is.False);
            Assert.That(((ItemCellBinding)view.ConsumableCells[0].Binding!).ConsumableId, Is.EqualTo("heal-mock-item"));
            Assert.That(view.ConsumableCells[3].Visible, Is.True);
            Assert.That(view.ConsumableCells[4].Visible, Is.False);
            slots[equipment.FindSlot("tool_2")] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("repairing_laser_mk1"), 1);
            snapshot = new EquipmentSnapshot(3, slots, WeaponGroupConfiguration.Empty, ["heal-mock-item"]);
            view.Render(equipment.Definitions, snapshot, new ItemVisuals());
            view.RenderConsumables(snapshot, inventory.InventorySnapshot);
            Assert.That(view.GetNode<Label>("Tools/Capacity/Value").Text, Is.EqualTo("2/5"));
            Assert.That(view.ConsumableCells[2].Visible, Is.True);
            Assert.That(view.ConsumableCells[3].Visible, Is.False);
        }
        finally { view.Free(); }
    }
}
