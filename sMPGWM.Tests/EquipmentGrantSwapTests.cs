using sMPGWM.Scripts.GameplayDataSystem;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class EquipmentGrantSwapTests
{
    [Test]
    public void SwappingGrantBearingSlotsRetainsBothSources()
    {
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var items = world.Players[1];
            var grants = world.Players[1].ControlledShip!.ShipRuntime.AbilityGrants;
            var weapon = (WeaponItemDefinition)GameplayDefinitions.Current.Items.GetById("vulcan_mk1") with
                { AbilityIds = Array.AsReadOnly(new[] { "shieldCapacityBoost" }) };
            var first = new ItemEntity(ItemEntityId.Create(), weapon, 1);
            var second = new ItemEntity(ItemEntityId.Create(), weapon, 1);
            var equipment = new ItemEntity?[items.ControlledShip!.EquipmentController.Definitions.Count];
            equipment[items.ControlledShip!.EquipmentController.FindSlot("weapon_fixture")] = new(ItemEntityId.Create(), GameplayDefinitions.Current.Items.GetById("basic_weapon_fixture"), 1);
            equipment[items.ControlledShip!.EquipmentController.FindSlot("weapon_1")] = first;
            equipment[items.ControlledShip!.EquipmentController.FindSlot("weapon_2")] = second;
            Assert.That(items.ControlledShip!.InventoryController.ItemStore.Confirm(items.ControlledShip!.InventoryController.ItemContainer, new ItemEntity?[items.ControlledShip!.InventoryController.Capacity], 1,
                items.ControlledShip!.EquipmentController.ItemContainer, equipment, 1), Is.True);
            Assert.That(grants.ContainsSource("item:" + first.Id, "shieldCapacityBoost"), Is.True);
            Assert.That(grants.ContainsSource("item:" + second.Id, "shieldCapacityBoost"), Is.True);
            Assert.That(items.Transfer(new(0, ItemCellAddress.Equipment("weapon_1"), first.Id,
                ItemCellAddress.Equipment("weapon_2"), second.Id, items.ControlledShip!.InventoryController.Revision, items.ControlledShip!.EquipmentController.Revision)),
                Is.EqualTo(TransferResult.Success));
            Assert.That(grants.ContainsSource("item:" + first.Id, "shieldCapacityBoost"), Is.True);
            Assert.That(grants.ContainsSource("item:" + second.Id, "shieldCapacityBoost"), Is.True);
        }
        finally
        {
            world.Free();
        }
    }
}

