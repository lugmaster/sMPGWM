using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ReloadCommandTests
{
    [Test]
    public void AmmunitionCapabilityAllowsReloadForOtherWeaponDefinitions()
    {
        var world = CreateWorld();
        try
        {
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            var equipment = ship.EquipmentController;
            var target = equipment.FindSlot("weapon_3");
            for (var i = 0; i < owner.ControlledShip!.InventoryController.InventorySnapshot.Slots.Count; i++)
            {
                var item = owner.ControlledShip!.InventoryController.InventorySnapshot.Slots[i];
                if (item?.DefinitionId != "mock_standard_medium_weapon") continue;
                Assert.That(world.ItemStore.TransferItem(item.Id, new(owner.ControlledShip!.InventoryController.ItemContainer.Id, i),
                    new(equipment.ItemContainer.Id, target), owner.ControlledShip!.InventoryController.Revision, equipment.Revision,
                    equipment.EquipmentSnapshot.Slots[target]!.Id), Is.EqualTo(sMPGWM.Scripts.ItemSystem.TransferResult.Success));
                item.WeaponRuntimeState!.TryAccept(0, 1, true);
                item.WeaponRuntimeState.CancelReload();
                var commands = new ReloadCommandProcessor(world);
                Assert.That(commands.TryEnqueue(new(1, 1, ship.EntityId, owner.ControlGeneration,
                    equipment.Revision, [item.Id.Value])), Is.True);
                commands.Step(1, _ => true);
                Assert.That(item.WeaponRuntimeState.IsReloading, Is.True);
                return;
            }
            Assert.Fail("Missing ammunition weapon fixture.");
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void ManualReloadWithoutGroupsRevalidatesQueuedEquipment()
    {
        var world = CreateWorld();
        try
        {
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            ship.EquipmentController.ApplyWeaponGroupDefinition([], []);
            var item = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")]!;
            var state = item.WeaponRuntimeState!;
            state.TryAccept(0, 15, true);
            var processor = new ReloadCommandProcessor(world);
            var result = ReloadResult.Pending;
            processor.Completed = (_, _, outcome) => result = outcome;
            var command = new PendingReload(1, 1, ship.EntityId, owner.ControlGeneration, ship.EquipmentController.Revision, [item.Id.Value]);
            Assert.That(processor.TryEnqueue(command), Is.True);
            processor.Step(1, _ => true);
            Assert.That(result, Is.EqualTo(ReloadResult.Applied));
            Assert.That(state.Rounds, Is.EqualTo(state.Capacity - 1));
            Assert.That(state.ReloadDeadlineTick, Is.EqualTo(1 + state.ReloadDurationTicks));
            state.CancelReload();
            Assert.That(processor.TryEnqueue(command with { Request = 2 }), Is.True);
            ship.EquipmentController.ApplyWeaponGroupDefinition(["weapon_1"], []);
            processor.Step(7, _ => true);
            Assert.That(result, Is.EqualTo(ReloadResult.InvalidBinding));
            Assert.That(state.IsReloading, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void MalformedBatchAndUnavailableControllerCannotStartReload()
    {
        var world = CreateWorld();
        try
        {
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            var item = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")]!;
            item.WeaponRuntimeState!.TryAccept(0, 15, true);
            var processor = new ReloadCommandProcessor(world);
            var command = new PendingReload(1, 1, ship.EntityId, owner.ControlGeneration, ship.EquipmentController.Revision, [item.Id.Value, ulong.MaxValue]);
            Assert.That(processor.TryEnqueue(command), Is.False);
            Assert.That(item.WeaponRuntimeState.IsReloading, Is.False);
            command = command with { Items = [item.Id.Value] };
            Assert.That(processor.TryEnqueue(command), Is.True);
            processor.Step(1, _ => false);
            Assert.That(item.WeaponRuntimeState.IsReloading, Is.False);
            Assert.That(processor.TryEnqueue(command), Is.True);
            processor.RemovePeer(1);
            processor.Step(2, _ => true);
            Assert.That(item.WeaponRuntimeState.IsReloading, Is.False);
            for (var i = 1; i <= 32; i++) Assert.That(processor.TryEnqueue(command with { Request = i }), Is.True);
            Assert.That(processor.TryEnqueue(command with { Request = 33 }), Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    private static GameWorld CreateWorld()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        return world;
    }
}
