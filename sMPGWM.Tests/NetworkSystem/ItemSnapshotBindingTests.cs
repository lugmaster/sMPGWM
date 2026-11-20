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
        host.ItemStore.CreateItems(host.InventoryController.ItemContainer, "ion_thruster", 1);
        using var snapshot = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.True);
        var inventory = client.InventoryController.InventorySnapshot;
        var equipment = client.EquipmentController.EquipmentSnapshot;
        var inventoryIdentity = client.PlayerSession.ReplicaInventoryIdentity;
        var equipmentIdentity = client.PlayerSession.ReplicaEquipmentIdentity;
        snapshot[identityField] = snapshot[identityField].AsInt64() + 1000;
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.False);
        Assert.That(client.InventoryController.InventorySnapshot, Is.SameAs(inventory));
        Assert.That(client.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
        Assert.That(client.PlayerSession.ReplicaInventoryIdentity, Is.EqualTo(inventoryIdentity));
        Assert.That(client.PlayerSession.ReplicaEquipmentIdentity, Is.EqualTo(equipmentIdentity));
    }

    [Test]
    public void UnassignedPlayerSnapshotIsEmptyAndCannotTransferFormerShipItems()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        host.ItemStore.CreateItems(host.InventoryController.ItemContainer, "ion_thruster", 1);
        using var initial = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(initial, client.PlayerSession), Is.True);
        var inventory = host.InventoryController.InventorySnapshot;
        var item = inventory.Slots[0]!;
        host.PlayerSession.AssignShip(null);
        client.PlayerSession.AssignShip(null);
        using var snapshot = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(snapshot[2].AsString(), Is.Empty);
        for (var index = 3; index <= 6; index++) Assert.That(snapshot[index].AsInt64(), Is.Zero);
        using var inventoryRows = snapshot[7].AsGodotArray();
        using var equipmentRows = snapshot[8].AsGodotArray();
        Assert.That(inventoryRows.Count, Is.Zero);
        Assert.That(equipmentRows.Count, Is.Zero);
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.True);
        Assert.That(client.PlayerSession.InventoryController, Is.Null);
        Assert.That(client.PlayerSession.ReplicaInventoryIdentity, Is.Zero);
        Assert.That(client.PlayerSession.ReplicaEquipmentIdentity, Is.Zero);
        var request = new TransferRequest(0, ItemCellAddress.Inventory(0), item.Id,
            ItemCellAddress.Inventory(1), null, host.InventoryController.Revision, host.EquipmentController.Revision);
        Assert.That(host.PlayerSession.Transfer(request), Is.EqualTo(TransferResult.InvalidSession));
        Assert.That(host.InventoryController.InventorySnapshot, Is.SameAs(inventory));
        snapshot[3] = 1L;
        Assert.That(ItemSnapshotCodec.Apply(snapshot, client.PlayerSession), Is.False);
    }
}
