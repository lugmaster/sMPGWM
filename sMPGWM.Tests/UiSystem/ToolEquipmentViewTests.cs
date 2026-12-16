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
    public void SharedPanelsRenderIndependentCapacitySlotsAndFireGroups()
    {
        using var equipment = new EquipmentController();
        var view = GD.Load<PackedScene>("res://scenes/ui/base/equipment_container.tscn").Instantiate<EquipmentContainer>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(view);
        try
        {
            var slots = new ItemEntity?[equipment.Definitions.Count];
            var fixtureSlot = equipment.FindSlot("tool_fixture");
            var toolSlot = equipment.FindSlot("tool_3");
            slots[fixtureSlot] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("basic_tool_fixture"), 1);
            var mining = slots[toolSlot] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("mining_laser_mk1"), 1);
            var groups = new WeaponGroupConfiguration(new[] { new WeaponGroupBinding(toolSlot, mining.Id, false, true) });
            var snapshot = new EquipmentSnapshot(2, slots, groups);
            view.Render(equipment.Definitions, snapshot, new ItemVisuals());
            view.RenderGroups(equipment.Definitions, snapshot, null);
            Assert.That(view.GetTabCount(), Is.EqualTo(5));
            Assert.That(view.GetTabControl(4), Is.SameAs(view.Stats));
            Assert.That(view.GetNode("Weapons"), Is.TypeOf<FixtureEquipmentPanel>());
            Assert.That(view.GetNode("Tools"), Is.TypeOf<FixtureEquipmentPanel>());
            Assert.That(view.GetNode<Label>("Weapons/Capacity/Value").Text, Is.EqualTo("0/0"));
            Assert.That(view.GetNode<Label>("Tools/Capacity/Value").Text, Is.EqualTo("1/3"));
            Assert.That(view.Cells[toolSlot].Visible, Is.True);
            Assert.That(((ItemCellBinding)view.Cells[toolSlot].Binding!).SlotKey, Is.EqualTo("tool_3"));
            Assert.That(view.Cells[equipment.FindSlot("tool_1")].Visible, Is.True);
            Assert.That(view.Cells[equipment.FindSlot("tool_2")].Visible, Is.False);
            Assert.That(((ItemCellBinding)view.Cells[fixtureSlot].Binding!).SlotKey, Is.EqualTo("tool_fixture"));
            var toolGroups = view.GetNode<VBoxContainer>("Tools/Groups");
            Assert.That(toolGroups.GetChildCount(), Is.EqualTo(2));
            Assert.That(view.GetNode("Weapons/Groups").GetChildCount(), Is.EqualTo(1));
            var row = toolGroups.GetChild<HBoxContainer>(1);
            Assert.That(row.GetNode<Label>("Label").Text, Is.EqualTo(mining.ItemDefinition.DisplayName));
            Assert.That(row.GetNode<CheckButton>("FirstButton").ButtonPressed, Is.False);
            Assert.That(row.GetNode<CheckButton>("SecondButton").ButtonPressed, Is.True);
            slots[toolSlot] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("repairing_laser_mk1"), 1);
            view.Render(equipment.Definitions, new EquipmentSnapshot(3, slots), new ItemVisuals());
            Assert.That(view.GetNode<Label>("Tools/Capacity/Value").Text, Is.EqualTo("0/3"));
            Assert.That(view.Cells[equipment.FindSlot("tool_1")].Visible, Is.False);
            Assert.That(view.Cells[toolSlot].Visible, Is.True);
        }
        finally { view.Free(); }
    }
}
