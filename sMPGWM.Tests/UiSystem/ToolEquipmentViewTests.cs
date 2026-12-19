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
    public void AmplifierShowsThreeRuntimePositionsAndOnlyOccupiedPositionGetsCooldown()
    {
        using var equipment = new EquipmentController();
        var view = GD.Load<PackedScene>("res://scenes/ui/base/equipment_container.tscn").Instantiate<EquipmentContainer>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(view);
        try
        {
            var slots = new ItemEntity?[equipment.Definitions.Count];
            var slot = equipment.FindSlot("hightech_slot_1");
            var items = GameplayDefinitions.Current.Items;
            var module = new ItemEntity(ItemEntityId.Create(), items.GetById("psionic_amplifier"), 1);
            var runtime = new ItemEntity(ItemEntityId.Create(), items.GetById("psionic_runtime_infection"), 1);
            runtime.CooldownDeadlineTicks[0] = 180;
            module.RuntimeSlots[1] = runtime;
            slots[slot] = module;
            view.Render(equipment.Definitions, new EquipmentSnapshot(1, slots, WeaponGroupConfiguration.Empty, []), new ItemVisuals());
            Assert.That(view.GetTabTitle(6), Is.EqualTo("Runtimes"));
            Assert.That(view.IsTabHidden(6), Is.False);
            Assert.That(view.RuntimeCells.Count, Is.EqualTo(3));
            for (var index = 0; index < 3; index++)
            {
                var cell = view.RuntimeCells[index];
                var binding = (ItemCellBinding)cell.Binding!;
                Assert.That(binding.ModuleId, Is.EqualTo(module.Id));
                Assert.That(binding.RuntimeSlot, Is.EqualTo(index));
                Assert.That(binding.Entity?.Id, Is.EqualTo(index == 1 ? runtime.Id : (ItemEntityId?)null));
                Assert.That(cell.GetChild<AbilityCooldownLabel>(-1).Text, Is.EqualTo(index == 1 ? "3s" : ""));
            }
            view.CurrentTab = 6;
            slots[slot] = null;
            view.Render(equipment.Definitions, new EquipmentSnapshot(2, slots, WeaponGroupConfiguration.Empty, []), new ItemVisuals());
            Assert.That(view.CurrentTab, Is.Zero);
            Assert.That(view.IsTabHidden(6), Is.True);
            Assert.That(view.RuntimeCells[1].Binding, Is.Null);
        }
        finally { view.Free(); }
    }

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
            var snapshot = new EquipmentSnapshot(2, slots, WeaponGroupConfiguration.Empty, ["repair_drone"]);
            view.RenderConsumables(snapshot, inventory.InventorySnapshot);
            view.Render(equipment.Definitions, snapshot, new ItemVisuals());
            view.RenderGroups(equipment.Definitions, snapshot, null);
            Assert.That(view.GetTabCount(), Is.EqualTo(7));
            Assert.That(view.GetTabTitle(5), Is.EqualTo("Abilities"));
            Assert.That(view.IsTabHidden(5), Is.False);
            Assert.That(view.IsTabHidden(6), Is.True);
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
            Assert.That(((ItemCellBinding)view.ConsumableCells[0].Binding!).ConsumableId, Is.EqualTo("repair_drone"));
            Assert.That(view.ConsumableCells[3].Visible, Is.True);
            Assert.That(view.ConsumableCells[4].Visible, Is.False);
            slots[equipment.FindSlot("tool_2")] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("repairing_laser_mk1"), 1);
            snapshot = new EquipmentSnapshot(3, slots, WeaponGroupConfiguration.Empty, ["repair_drone"]);
            view.Render(equipment.Definitions, snapshot, new ItemVisuals());
            view.RenderConsumables(snapshot, inventory.InventorySnapshot);
            Assert.That(view.GetNode<Label>("Tools/Capacity/Value").Text, Is.EqualTo("2/5"));
            Assert.That(view.ConsumableCells[2].Visible, Is.True);
            Assert.That(view.ConsumableCells[3].Visible, Is.False);
        }
        finally { view.Free(); }
    }
}
