using sMPGWM.Scripts.StatSystem;
using System.Reflection;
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
            ship.ShipRuntime.AbilityGrants.SetSource("skill:pilot", new[] { "shieldCapacityBoost" });
            Assert.That(world.ItemStore.CreateItems(owner.ControlledShip!.InventoryController.ItemContainer, "electromagnetic_deflector", 1), Is.EqualTo(InventoryResult.Success));
            var generator = owner.ControlledShip!.InventoryController.InventorySnapshot.Slots[0]!;
            var slot = ItemCellAddress.Equipment("shield_generator");
            Assert.That(owner.Transfer(new(0, ItemCellAddress.Inventory(0), generator.Id, slot, null,
                owner.ControlledShip!.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
            ship.ShipRuntime.InitializeResources();
            ship.ShipRuntime.SetShieldCurrent(17);
            Assert.That(ItemSnapshotCodec.Apply(ItemSnapshotCodec.Encode(owner), client), Is.True);
            var source = "item:" + generator.Id;
            var grants = (Dictionary<StatContributionSource, string[]>)typeof(AbilityGrants)
                .GetField("_ownedSources", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(clientShip.ShipRuntime.AbilityGrants)!;
            var typedSource = new StatContributionSource(StatContributionKind.Equipment, (long)generator.Id.Value);
            var original = grants[typedSource];
            world.ItemStore.CreateItems(owner.ControlledShip!.InventoryController.ItemContainer, "mock_standard_consumable", 7);
            Assert.That(ItemSnapshotCodec.Apply(ItemSnapshotCodec.Encode(owner), client), Is.True);
            Assert.That(grants[typedSource], Is.SameAs(original));
            clientShip.EquipmentController.NotifyObservers();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 120; i++) clientShip.EquipmentController.NotifyObservers();
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - allocated, Is.Zero);
            var stats = ship.ResolvedShipStats;
            Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("shield_generator")]!.Id, Is.EqualTo(generator.Id));
            Assert.That(ship.ShipRuntime.AbilityGrants.ContainsSource(source, "shieldCapacityBoost"), Is.True);
            Assert.That(ship.ShipRuntime.AbilityGrants.ContainsSource("skill:pilot", "shieldCapacityBoost"), Is.True);
            Assert.That(replacement.ShipRuntime.AbilityGrants.ContainsSource(source, "shieldCapacityBoost"), Is.False);
            Assert.That(ship.ResolvedShipStats, Is.EqualTo(stats));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(17));
            owner.Dispose();
            Assert.That(ship.ShipRuntime.AbilityGrants.ContainsSource(source, "shieldCapacityBoost"), Is.True);
            ship.ReleaseEquipment();
            Assert.That(ship.ShipRuntime.AbilityGrants.ContainsSource(source, "shieldCapacityBoost"), Is.False);
            Assert.That(ship.ShipRuntime.AbilityGrants.ContainsSource("skill:pilot", "shieldCapacityBoost"), Is.True);
            Assert.Throws<KeyNotFoundException>(() => world.ItemStore.GetItem(generator.Id));
        }
        finally
        {
            world.Free();
            clientWorld.Free();
        }
    }
}
