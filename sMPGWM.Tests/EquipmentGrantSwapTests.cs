using sMPGWM.Scripts.GameplayDataSystem;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class EquipmentGrantSwapTests
{
    [Test]
    public void ChangingInstalledEquipmentDuringGraceRevealsShipAndStartsDeviceCooldown()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var equipment = ship.EquipmentController;
        var runtime = ship.ShipRuntime;
        var device = ItemFixture.Place(world.ItemStore, equipment.ItemContainer,
            equipment.FindSlot("hightech_slot_1"), "cloaking_device");
        runtime.AdvanceResources(0);
        runtime.StartCloak("cloak", 1, 40, 360, (long)device.Id.Value, device);

        var slot = equipment.FindSlot("weapon_1");
        var weapon = equipment.EquipmentSnapshot.Slots[slot]!;
        Assert.That(equipment.SetWeaponGroups(slot, weapon.Id, equipment.Revision, false, true), Is.EqualTo(TransferResult.Success));
        Assert.That(runtime.IsCloaked, Is.True);
        var transfer = new TransferRequest(0, ItemCellAddress.Equipment("weapon_1"), weapon.Id, ItemCellAddress.Inventory(0),
            null, ship.InventoryController.Revision, equipment.Revision);
        Assert.That(world.Players[1].Transfer(transfer with { EquipmentRevision = 0 }, 2), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(runtime.IsCloaked, Is.True);
        Assert.That(world.Players[1].Transfer(transfer, 3), Is.EqualTo(TransferResult.Success));
        Assert.That(runtime.IsCloaked, Is.False);
        Assert.That(device.CooldownDeadlineTicks[0], Is.EqualTo(363));
        Assert.That(runtime.Deadline("cloak", (long)device.Id.Value), Is.EqualTo(363));
    }

    [Test]
    public void SwappingGrantBearingSlotsRetainsBothSources()
    {
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var items = world.Players[1];
            var ship = items.ControlledShip!;
            var weapon = (WeaponItemDefinition)GameplayDefinitions.Current.Items.GetById("vulcan_mk1") with
                { Abilities = [new("shieldRecharge", 2000, [])] };
            var first = new ItemEntity(ItemEntityId.Create(), weapon, 1);
            var second = new ItemEntity(ItemEntityId.Create(), weapon, 1);
            var equipment = new ItemEntity?[items.ControlledShip!.EquipmentController.Definitions.Count];
            equipment[items.ControlledShip!.EquipmentController.FindSlot("weapon_1")] = first;
            equipment[items.ControlledShip!.EquipmentController.FindSlot("weapon_2")] = second;
            Assert.That(items.ControlledShip!.InventoryController.ItemStore.Confirm(items.ControlledShip!.InventoryController.ItemContainer, new ItemEntity?[items.ControlledShip!.InventoryController.Capacity], 1,
                items.ControlledShip!.EquipmentController.ItemContainer, equipment, 1), Is.True);
            Assert.That(ship.ProvidesEquipmentAbility("weapon_1", (long)first.Id.Value, "shieldRecharge"), Is.True);
            Assert.That(ship.ProvidesEquipmentAbility("weapon_2", (long)second.Id.Value, "shieldRecharge"), Is.True);
            Assert.That(items.Transfer(new(0, ItemCellAddress.Equipment("weapon_1"), first.Id,
                ItemCellAddress.Equipment("weapon_2"), second.Id, items.ControlledShip!.InventoryController.Revision, items.ControlledShip!.EquipmentController.Revision)),
                Is.EqualTo(TransferResult.Success));
            Assert.That(ship.ProvidesEquipmentAbility("weapon_2", (long)first.Id.Value, "shieldRecharge"), Is.True);
            Assert.That(ship.ProvidesEquipmentAbility("weapon_1", (long)second.Id.Value, "shieldRecharge"), Is.True);
        }
        finally
        {
            world.Free();
        }
    }
}

