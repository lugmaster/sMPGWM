using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using ItemLocation = sMPGWM.Scripts.ItemSystem.ItemLocation;

namespace sMPGWM.Tests.ItemSystem;

[TestFixture]
[Category("Godot")]
public class ItemSystemTests
{
    [Test]
    public void DestroyContainer_RemovesOnlyOwnedItemsAndIsIdempotent()
    {
        var store = new ItemStore();
        using var inventory = new InventoryController(store);
        using var retained = new InventoryController(store);
        store.CreateItems(inventory.ItemContainer, Engine, 1);
        store.CreateItems(retained.ItemContainer, Engine, 1);
        var removedId = inventory.InventorySnapshot.Slots[0]!.Id;
        var retainedId = retained.InventorySnapshot.Slots[0]!.Id;
        inventory.Dispose();
        inventory.Dispose();
        Assert.Throws<KeyNotFoundException>(() => store.GetItem(removedId));
        Assert.Throws<KeyNotFoundException>(() => store.GetLocation(removedId));
        Assert.That(inventory.ItemContainer.Capacity, Is.Zero);
        Assert.That(store.GetItem(retainedId).Id, Is.EqualTo(retainedId));
        Assert.That(store.GetLocation(retainedId).ContainerId, Is.EqualTo(retained.ItemContainer.Id));
        Assert.That(store.CreateItems(inventory.ItemContainer, Engine, 1), Is.EqualTo(InventoryResult.Disposed));
    }

    private const string Engine = "ion_thruster";
    private const string Consumable = "mock_standard_consumable";

    [Test]
    public void ContainerSubscriberFailure_PropagatesAndResetsPublicationGuard()
    {
        var store = new ItemStore();
        var container = store.CreateContainer(2);
        var failure = new InvalidOperationException("Broken container subscriber");
        var laterCalled = false;
        container.Changed += () => throw failure;
        container.Changed += () => laterCalled = true;

        Assert.That(Assert.Throws<InvalidOperationException>(() => store.CreateItems(container, Engine, 1)), Is.SameAs(failure));
        Assert.That(laterCalled, Is.False);
        Assert.That(store.Publishing, Is.False);
        var id = container.Slots[0]!.Value;
        Assert.That(store.GetLocation(id), Is.EqualTo(new ItemLocation(container.Id, 0)));
    }

    [Test]
    public void InventoryAndChest_MoveTheSameInstanceAndUpdateItsLocation()
    {
        var store = new ItemStore();
        using var inventory = new InventoryController(store);
        var chest = store.CreateContainer(2);
        store.CreateItems(inventory.ItemContainer, Engine, 1);
        var item = inventory.InventorySnapshot.Slots[0]!;
        var source = store.GetLocation(item.Id);
        var destination = new ItemLocation(chest.Id, 1);

        Assert.That(store.TransferItem(item.Id, source, destination, inventory.Revision, chest.Revision), Is.EqualTo(TransferResult.Success));
        Assert.That(inventory.InventorySnapshot.Slots[0], Is.Null);
        Assert.That(chest.Slots[1], Is.EqualTo(item.Id));
        Assert.That(store.GetItem(item.Id), Is.SameAs(item));
        Assert.That(store.GetLocation(item.Id), Is.EqualTo(destination));
    }

    [Test]
    public void FixedCapacityCreationFailure_LeavesExistingStateUntouched()
    {
        var store = new ItemStore();
        var chest = store.CreateContainer(1);
        store.CreateItems(chest, Consumable, 7);
        var id = chest.Slots[0]!.Value;
        var item = store.GetItem(id);
        var revision = chest.Revision;
        Assert.That(store.CreateItems(chest, Consumable, 4), Is.EqualTo(InventoryResult.CapacityExceeded));
        Assert.That(chest.Revision, Is.EqualTo(revision));
        Assert.That(store.GetItem(id), Is.SameAs(item));
        Assert.That(store.GetLocation(id), Is.EqualTo(new ItemLocation(chest.Id, 0)));
    }

    [Test]
    public void Swap_ValidatesBothDestinationsBeforeCommitting()
    {
        var store = new ItemStore();
        var first = store.CreateContainer(1, accepts: (_, definition, _) => definition.Id == Engine);
        var second = store.CreateContainer(1);
        store.CreateItems(first, Engine, 1);
        store.CreateItems(second, Consumable, 1);
        var id = first.Slots[0]!.Value;
        var other = second.Slots[0]!.Value;
        Assert.That(store.TransferItem(id, store.GetLocation(id), new(second.Id, 0),
            first.Revision, second.Revision, other), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(first.Slots[0], Is.EqualTo(id));
        Assert.That(second.Slots[0], Is.EqualTo(other));
        Assert.That(store.GetLocation(id), Is.EqualTo(new ItemLocation(first.Id, 0)));
    }

    [Test]
    public void Observers_SeeBothCommittedLocationsAndCannotMutateAnotherContainer()
    {
        var store = new ItemStore();
        using var first = new InventoryController(store);
        using var second = new InventoryController(store);
        store.CreateItems(first.ItemContainer, Engine, 1);
        var id = first.InventorySnapshot.Slots[0]!.Id;
        var destination = new ItemLocation(second.ItemContainer.Id, 0);
        var observed = false;
        first.Changed += _ =>
        {
            Assert.That(second.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(id));
            Assert.That(store.GetLocation(id), Is.EqualTo(destination));
            Assert.That(store.CreateItems(second.ItemContainer, Engine, 1), Is.EqualTo(InventoryResult.PublicationInProgress));
            observed = true;
        };
        Assert.That(store.TransferItem(id, store.GetLocation(id), destination, first.Revision, second.Revision),
            Is.EqualTo(TransferResult.Success));
        Assert.That(observed, Is.True);
    }

    [Test]
    public void SecondRequestFromOldSource_CannotMoveAnAlreadyTransferredItem()
    {
        var store = new ItemStore();
        var source = store.CreateContainer(1);
        var first = store.CreateContainer(1);
        var second = store.CreateContainer(1);
        store.CreateItems(source, Engine, 1);
        var id = source.Slots[0]!.Value;
        var oldLocation = store.GetLocation(id);
        var oldRevision = source.Revision;
        store.TransferItem(id, oldLocation, new(first.Id, 0), oldRevision, first.Revision);
        Assert.That(store.TransferItem(id, oldLocation, new(second.Id, 0), oldRevision, second.Revision),
            Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(store.TransferItem(id, oldLocation, new(second.Id, 0), source.Revision, second.Revision),
            Is.EqualTo(TransferResult.StaleEntity));
        Assert.That(second.Slots[0], Is.Null);
        Assert.That(store.GetLocation(id), Is.EqualTo(new ItemLocation(first.Id, 0)));
    }
}
