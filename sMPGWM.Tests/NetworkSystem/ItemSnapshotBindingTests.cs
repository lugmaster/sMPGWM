using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ItemSnapshotBindingTests
{
    [TestCase(3)]
    [TestCase(4)]
    public void SameGenerationRejectsChangedContainerIdentityWithoutMutation(int identityField)
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        host.Store.CreateItems(host.Inventory.Container, "mock_standard_engine", 1);
        using var snapshot = ItemSnapshotCodec.Encode(host.Player);
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.Player), Is.True);
        var inventory = client.Inventory.Snapshot;
        var equipment = client.Equipment.Snapshot;
        var inventoryIdentity = client.Player.ReplicaInventoryIdentity;
        var equipmentIdentity = client.Player.ReplicaEquipmentIdentity;
        snapshot[identityField] = snapshot[identityField].AsInt64() + 1000;
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.Player), Is.False);
        Assert.That(client.Inventory.Snapshot, Is.SameAs(inventory));
        Assert.That(client.Equipment.Snapshot, Is.SameAs(equipment));
        Assert.That(client.Player.ReplicaInventoryIdentity, Is.EqualTo(inventoryIdentity));
        Assert.That(client.Player.ReplicaEquipmentIdentity, Is.EqualTo(equipmentIdentity));
    }

    [Test]
    public void UnassignedPlayerSnapshotIsEmptyAndCannotTransferFormerShipItems()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        host.Store.CreateItems(host.Inventory.Container, "mock_standard_engine", 1);
        using var initial = ItemSnapshotCodec.Encode(host.Player);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.Player), Is.True);
        var inventory = host.Inventory.Snapshot;
        var item = inventory.Slots[0]!;
        host.Player.AssignShip(null);
        client.Player.AssignShip(null);
        using var snapshot = ItemSnapshotCodec.Encode(host.Player);
        Assert.That(snapshot[2].AsString(), Is.Empty);
        for (var index = 3; index <= 6; index++) Assert.That(snapshot[index].AsInt64(), Is.Zero);
        using var inventoryRows = snapshot[7].AsGodotArray();
        using var equipmentRows = snapshot[8].AsGodotArray();
        Assert.That(inventoryRows.Count, Is.Zero);
        Assert.That(equipmentRows.Count, Is.Zero);
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.Player), Is.True);
        Assert.That(client.Player.Inventory, Is.Null);
        Assert.That(client.Player.ReplicaInventoryIdentity, Is.Zero);
        Assert.That(client.Player.ReplicaEquipmentIdentity, Is.Zero);
        var request = new TransferRequest(0, ItemCellAddress.Inventory(0), item.Id,
            ItemCellAddress.Inventory(1), null, host.Inventory.Revision, host.Equipment.Revision);
        Assert.That(host.Player.Transfer(request), Is.EqualTo(TransferResult.InvalidSession));
        Assert.That(host.Inventory.Snapshot, Is.SameAs(inventory));
        snapshot[3] = 1L;
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.Player), Is.False);
    }
}
