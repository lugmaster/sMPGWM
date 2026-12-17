using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;
namespace sMPGWM.Tests;
[Category("Godot")]
public sealed class EquipmentGrantLifecycleTests
{
    [Test]
    public void UnchangedSnapshotsPreserveGrantsAndEquipmentReleaseCleansUp()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var clientWorld = new GameWorld();
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(clientWorld);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            world.ApproveSpawn(2, new("fighter"));
            clientWorld.ApplyTopology(world.CaptureTopology());
            var owner = world.Players[1];
            var other = world.Players[2];
            var ship = owner.ControlledShip!;
            var replacement = other.ControlledShip!;
            var client = clientWorld.Players[1];
            var clientShip = client.ControlledShip!;
            Assert.That(world.ItemStore.CreateItems(owner.ControlledShip!.InventoryController.ItemContainer, "electromagnetic_deflector", 1), Is.EqualTo(InventoryResult.Success));
            var generator = owner.ControlledShip!.InventoryController.InventorySnapshot.Slots[0]!;
            var slot = ItemCellAddress.Equipment("shield_generator");
            Assert.That(owner.Transfer(new(0, ItemCellAddress.Inventory(0), generator.Id, slot, null,
                owner.ControlledShip!.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
            ship.ShipRuntime.InitializeResources();
            ship.ShipRuntime.SetShieldCurrent(17);
            Assert.That(ItemSnapshotCodec.Apply(ItemSnapshotCodec.Encode(owner), client), Is.True);
            var source = AbilitySource.Equipment("shield_generator", (long)generator.Id.Value);
            Assert.That(clientShip.AbilitySet.TryGetSource("shieldRecharge", out var original), Is.True);
            Assert.That(original, Is.EqualTo(source));
            world.ItemStore.CreateItems(owner.ControlledShip!.InventoryController.ItemContainer, "repair_drone", 7);
            Assert.That(ItemSnapshotCodec.Apply(ItemSnapshotCodec.Encode(owner), client), Is.True);
            Assert.That(clientShip.AbilitySet.TryGetSource("shieldRecharge", out var confirmed), Is.True);
            Assert.That(confirmed, Is.EqualTo(original));
            clientShip.EquipmentController.NotifyObservers();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 120; i++) clientShip.EquipmentController.NotifyObservers();
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - allocated, Is.Zero);
            var stats = ship.ResolvedShipStats;
            Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("shield_generator")]!.Id, Is.EqualTo(generator.Id));
            Assert.That(ship.ProvidesEquipmentAbility(source.Key, source.Entity, "shieldRecharge"), Is.True);
            Assert.That(replacement.ProvidesEquipmentAbility(source.Key, source.Entity, "shieldRecharge"), Is.False);
            Assert.That(ship.ResolvedShipStats, Is.EqualTo(stats));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(17));
            owner.Dispose();
            Assert.That(ship.ProvidesEquipmentAbility(source.Key, source.Entity, "shieldRecharge"), Is.True);
            ship.ReleaseEquipment();
            Assert.That(ship.ProvidesEquipmentAbility(source.Key, source.Entity, "shieldRecharge"), Is.False);
            Assert.Throws<KeyNotFoundException>(() => world.ItemStore.GetItem(generator.Id));
        }
        finally
        {
            world.Free();
            clientWorld.Free();
        }
    }
}
