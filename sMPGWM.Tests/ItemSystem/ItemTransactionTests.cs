using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.ItemSystem;

[Category("Godot")]
public sealed class ItemTransactionTests
{
    [Test]
    public void CommitAndRollbackKeepRetainedViewsAndIndexesConsistent()
    {
        var store = new ItemStore();
        using var source = new InventoryController(store);
        using var destination = new InventoryController(store);
        Assert.That(store.CreateItems(source.ItemContainer, "iron_ore", 5), Is.EqualTo(InventoryResult.Success));
        var before = source.InventorySnapshot;
        var oldIds = source.ItemContainer.Slots;
        var item = before.Slots[0]!;
        Assert.That(store.TryPrepareItemTransfer(source.ItemContainer, destination.ItemContainer, item.Id, 2, 0, out var change), Is.True);
        change!.Install();
        var committedSource = source.InventorySnapshot;
        var committedDestination = destination.InventorySnapshot;
        var moved = committedDestination.Slots[0]!;
        Assert.That(before.Slots[0]!.Count, Is.EqualTo(5));
        Assert.That(oldIds[0], Is.EqualTo(item.Id));
        Assert.That(committedSource.Slots[0]!.Count, Is.EqualTo(3));
        Assert.That(store.GetLocation(moved.Id), Is.EqualTo(new ItemLocation(destination.ItemContainer.Id, 0)));
        change.Rollback();
        Assert.That(source.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(5));
        Assert.That(destination.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(store.GetItem(item.Id).Count, Is.EqualTo(5));
        Assert.Throws<KeyNotFoundException>(() => store.GetItem(moved.Id));
        Assert.That(committedSource.Slots[0]!.Count, Is.EqualTo(3));
        Assert.That(committedDestination.Slots[0]!.Count, Is.EqualTo(2));
    }

    [Test]
    public void GrowthRollbackRestoresCapacityAndOriginalSlotView()
    {
        var store = new ItemStore();
        var source = store.CreateContainer(1, 0);
        var destination = store.CreateContainer(0, 1);
        Assert.That(store.CreateItems(source, "iron_ore", 1), Is.EqualTo(InventoryResult.Success));
        var ids = source.Slots;
        var item = source.Entities[0]!;
        Assert.That(store.TryPrepareItemTransfer(source, destination, item.Id, 1, -1, out var change), Is.True);
        change!.Install();
        Assert.That(destination.Capacity, Is.EqualTo(1));
        Assert.That(destination.Slots[0], Is.EqualTo(item.Id));
        change.Rollback();
        Assert.That(destination.Capacity, Is.Zero);
        Assert.That(source.Slots, Is.SameAs(ids));
        Assert.That(store.GetLocation(item.Id), Is.EqualTo(new ItemLocation(source.Id, 0)));
    }

    [Test]
    public void PreparedJournalDoesNotRetainReusableScratchArrays()
    {
        var store = new ItemStore();
        var source = store.CreateContainer(2, 0);
        var destination = store.CreateContainer(2, 0);
        Assert.That(store.CreateItems(source, "iron_ore", 5), Is.EqualTo(InventoryResult.Success));
        var item = source.Entities[0]!;
        Assert.That(store.TryPrepareItemTransfer(source, destination, item.Id, 2, 0, out var first), Is.True);
        Assert.That(store.TryPrepareItemTransfer(source, destination, item.Id, 4, 1, out _), Is.True);
        first!.Install();
        Assert.That(source.Entities[0]!.Count, Is.EqualTo(3));
        Assert.That(destination.Entities[0]!.Count, Is.EqualTo(2));
        Assert.That(destination.Entities[1], Is.Null);
    }

    [Test]
    public void TransferPreparationAllocationsDoNotScaleWithContainerCapacity()
    {
        var small = Measure(64);
        var large = Measure(ItemContainer.MaxCapacity);
        var mixed = Measure(64, ItemContainer.MaxCapacity);
        TestContext.Progress.WriteLine($"100 warmed item transfers: 64 slots={small} bytes; 4096 slots={large} bytes.");
        Assert.That(large, Is.LessThanOrEqualTo(small + 4096));
        Assert.That(mixed, Is.LessThanOrEqualTo(small + 4096));
    }

    private static long Measure(int capacity, int? destinationCapacity = null)
    {
        var store = new ItemStore();
        var source = store.CreateContainer(capacity, 0);
        var destination = store.CreateContainer(destinationCapacity ?? capacity, 0);
        Assert.That(store.CreateItems(source, "iron_ore", 1), Is.EqualTo(InventoryResult.Success));
        var item = source.Entities[0]!;
        for (var index = 0; index < 16; index++) Move();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 100; index++) Move();
        return GC.GetAllocatedBytesForCurrentThread() - before;

        void Move()
        {
            if (!store.TryPrepareItemTransfer(source, destination, item.Id, 1, 0, out var change))
                throw new AssertionException("Transfer preparation failed.");
            change!.Install();
            (source, destination) = (destination, source);
        }
    }
}
