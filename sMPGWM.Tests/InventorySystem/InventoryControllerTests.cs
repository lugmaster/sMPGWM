using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.InventorySystem;

[TestFixture]
[Category("Godot")]
public class InventoryControllerTests
{
    private static readonly string Engine = "ion_thruster";
    private static readonly string Repair = "mock_standard_consumable";
    private static readonly string Resource = "lithium_ore";
    private const int InitialCapacity = InventoryController.InitialCapacity;
    private const int GrowthChunk = InventoryController.GrowthChunk;

    [Test]
    public void NewInventory_HasConfiguredGenuineEmptyAddresses()
    {
        using var inventory = new InventoryController();
        Assert.That(inventory.Capacity, Is.EqualTo(InitialCapacity));
        Assert.That(inventory.Revision, Is.Zero);
        Assert.That(inventory.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(inventory.InventorySnapshot.EmptyAddresses.Count, Is.EqualTo(InitialCapacity));
        for (var address = 0; address < InitialCapacity; address++)
            Assert.That(inventory.InventorySnapshot.EmptyAddresses[address], Is.EqualTo(address));
    }

    [TestCase(1, InitialCapacity)]
    [TestCase(InitialCapacity, InitialCapacity)]
    [TestCase(InitialCapacity + 1, InitialCapacity + GrowthChunk)]
    [TestCase(InitialCapacity + GrowthChunk, InitialCapacity + GrowthChunk)]
    [TestCase(InitialCapacity + GrowthChunk + 1, InitialCapacity + 2 * GrowthChunk)]
    [TestCase(InitialCapacity + 2 * GrowthChunk + 1, InitialCapacity + 3 * GrowthChunk)]
    public void BulkAdd_GrowsInConfiguredChunks(int quantity, int capacity)
    {
        using var inventory = new InventoryController();
        var notifications = 0;
        InventorySnapshot? observed = null;
        inventory.Changed += snapshot =>
        {
            notifications++;
            observed = snapshot;
        };

        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, quantity), Is.EqualTo(InventoryResult.Success));
        Assert.That(inventory.Capacity, Is.EqualTo(capacity));
        var ids = new HashSet<ItemEntityId>();
        Assert.That(inventory.InventorySnapshot.Occupied.Count, Is.EqualTo(quantity));
        for (var address = 0; address < quantity; address++)
        {
            var entry = inventory.InventorySnapshot.Occupied[address];
            Assert.That(entry.Address, Is.EqualTo(address));
            Assert.That(ids.Add(entry.Entity.Id), Is.True);
        }
        Assert.That(inventory.Revision, Is.EqualTo(1));
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(observed, Is.SameAs(inventory.InventorySnapshot));
        Assert.That(observed!.Occupied.Count, Is.EqualTo(quantity));
    }

    [Test]
    public void Add_FillsPartialStacksBeforeHolesInStorageOrderAndPreservesIds()
    {
        using var inventory = new InventoryController();
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 3, Repair, 7);
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 7, Repair, 5);
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 9, Engine);
        var before = inventory.InventorySnapshot;

        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Repair, 6), Is.EqualTo(InventoryResult.Success));
        Assert.That(inventory.InventorySnapshot.Slots[3]!.Count, Is.EqualTo(10));
        Assert.That(inventory.InventorySnapshot.Slots[7]!.Count, Is.EqualTo(8));
        Assert.That(inventory.InventorySnapshot.Slots[0], Is.Null);
        Assert.That(inventory.InventorySnapshot.Slots[3]!.Id, Is.EqualTo(before.Slots[3]!.Id));
        Assert.That(inventory.InventorySnapshot.Slots[7]!.Id, Is.EqualTo(before.Slots[7]!.Id));
        Assert.That(inventory.InventorySnapshot.Slots[9], Is.SameAs(before.Slots[9]));
        Assert.That(before.Slots[3]!.Count, Is.EqualTo(7));

        inventory.ItemStore.CreateItems(inventory.ItemContainer, Repair, 15);
        Assert.That(inventory.InventorySnapshot.Slots[0]!.Count, Is.EqualTo(10));
        Assert.That(inventory.InventorySnapshot.Slots[1]!.Count, Is.EqualTo(3));
        Assert.That(inventory.InventorySnapshot.Slots[7]!.Count, Is.EqualTo(10));
        Assert.That(TotalQuantity(inventory.InventorySnapshot), Is.EqualTo(34));
    }

    [Test]
    public void FullStacks_AllocateNextStackAndRetainExistingIdentity()
    {
        using var inventory = new InventoryController();
        var stackLimit = GameplayDefinitions.Current.Items.GetById(Repair).StackLimit;
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Repair, (long)InitialCapacity * stackLimit);
        var before = inventory.InventorySnapshot;
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Repair, 1);
        Assert.That(inventory.Capacity, Is.EqualTo(InitialCapacity + GrowthChunk));
        for (var address = 0; address < InitialCapacity; address++)
            Assert.That(inventory.InventorySnapshot.Slots[address], Is.SameAs(before.Slots[address]));
        Assert.That(inventory.InventorySnapshot.Slots[InitialCapacity]!.Count, Is.EqualTo(1));
        Assert.That(inventory.InventorySnapshot.Slots[InitialCapacity]!.Id, Is.Not.EqualTo(before.Slots[0]!.Id));
    }

    [Test]
    public void BulkAddition_CrossesStackBoundariesWithoutLosingQuantity()
    {
        using var inventory = new InventoryController();
        var limit = GameplayDefinitions.Current.Items.GetById(Resource).StackLimit;
        var quantity = (long)limit * 2 + 3;
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Resource, quantity);
        Assert.That(inventory.InventorySnapshot.Occupied.Count, Is.EqualTo(3));
        Assert.That(inventory.InventorySnapshot.Occupied[0].Entity.Count, Is.EqualTo(limit));
        Assert.That(inventory.InventorySnapshot.Occupied[1].Entity.Count, Is.EqualTo(limit));
        Assert.That(inventory.InventorySnapshot.Occupied[2].Entity.Count, Is.EqualTo(3));
        Assert.That(TotalQuantity(inventory.InventorySnapshot), Is.EqualTo(quantity));
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Resource, limit);
        Assert.That(TotalQuantity(inventory.InventorySnapshot), Is.EqualTo(quantity + limit));
    }

    [TestCase(-1, InventoryResult.NegativeQuantity)]
    [TestCase(0, InventoryResult.NoChange)]
    [TestCase(long.MaxValue, InventoryResult.CapacityExceeded)]
    [TestCase((long)int.MaxValue, InventoryResult.CapacityExceeded)]
    public void InvalidOrNoopAdd_PreservesExactSnapshotAndPublishesNothing(long quantity, InventoryResult expected)
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Repair, 7);
        var before = inventory.InventorySnapshot;
        var notifications = 0;
        inventory.Changed += _ => notifications++;
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, quantity), Is.EqualTo(expected));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(notifications, Is.Zero);
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Resource, long.MaxValue), Is.EqualTo(InventoryResult.CapacityExceeded));
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Repair, long.MaxValue), Is.EqualTo(InventoryResult.CapacityExceeded));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
    }

    [Test]
    public void NullDefinition_WithPositiveQuantity_ThrowsWithoutChangingInventory()
    {
        using var inventory = new InventoryController();
        var before = inventory.InventorySnapshot;
        var notifications = 0;
        inventory.Changed += _ => notifications++;

        Assert.Throws<ArgumentNullException>(() => inventory.ItemStore.CreateItems(inventory.ItemContainer, null!, 1));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(notifications, Is.Zero);
    }

    [TestCase(0, InventoryResult.NoChange)]
    [TestCase(1, InventoryResult.UnknownDefinition)]
    public void UnknownDefinition_OnlyRequiresLookupForPositiveQuantity(long quantity, InventoryResult expected)
    {
        using var inventory = new InventoryController();
        var before = inventory.InventorySnapshot;
        var notifications = 0;
        inventory.Changed += _ => notifications++;

        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, "missing", quantity), Is.EqualTo(expected));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        Assert.That(notifications, Is.Zero);
    }

    [Test]
    public void TransferOut_LeavesHolesAndNeverShrinks()
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, InitialCapacity + 1);
        var retained = inventory.InventorySnapshot.Slots[InitialCapacity];
        ItemFixture.MoveAway(inventory.ItemStore, inventory.ItemContainer, 0);
        Assert.That(inventory.Capacity, Is.EqualTo(InitialCapacity + GrowthChunk));
        Assert.That(inventory.InventorySnapshot.Slots[InitialCapacity], Is.SameAs(retained));
        Assert.That(inventory.InventorySnapshot.EmptyAddresses[0], Is.Zero);
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 1);
        Assert.That(inventory.Capacity, Is.EqualTo(InitialCapacity + GrowthChunk));
        Assert.That(inventory.InventorySnapshot.Slots[0], Is.Not.Null);
        Assert.That(inventory.InventorySnapshot.Slots[InitialCapacity], Is.SameAs(retained));
    }

    [Test]
    public void Snapshots_DoNotExposeWritableStorage()
    {
        using var inventory = new InventoryController();
        ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, 2, Engine);
        var before = inventory.InventorySnapshot;
        var slots = new ItemEntity?[before.Capacity];
        for (var address = 0; address < slots.Length; address++) slots[address] = before.Slots[address];
        slots[2] = null;
        Assert.That(inventory.InventorySnapshot.Slots[2], Is.Not.Null);
        Assert.Throws<NotSupportedException>(() => ((IList<ItemEntity?>)inventory.InventorySnapshot.Slots)[2] = null);
        Assert.Throws<NotSupportedException>(() => ((IList<InventoryEntry>)inventory.InventorySnapshot.Occupied).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<int>)inventory.InventorySnapshot.EmptyAddresses).Clear());
        ItemFixture.MoveAway(inventory.ItemStore, inventory.ItemContainer, 2);
        Assert.That(inventory.InventorySnapshot.Slots[2], Is.Null);
        Assert.That(before.Slots[2], Is.Not.Null);
    }

    [Test]
    public void Notifications_RejectReentrantMutation()
    {
        using var inventory = new InventoryController();
        var reentrant = InventoryResult.Success;
        InventorySnapshot? observed = null;
        inventory.Changed += snapshot =>
        {
            reentrant = inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 1);
            observed = snapshot;
        };
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(observed, Is.SameAs(inventory.InventorySnapshot));
        Assert.That(reentrant, Is.EqualTo(InventoryResult.PublicationInProgress));
        Assert.That(inventory.Revision, Is.EqualTo(1));
    }

    [TestCase(typeof(InvalidOperationException))]
    [TestCase(typeof(OverflowException))]
    [TestCase(typeof(OutOfMemoryException))]
    public void SubscriberFailure_PropagatesOriginalExceptionAndStopsNotifications(Type exceptionType)
    {
        using var inventory = new InventoryController();
        var failure = (Exception)Activator.CreateInstance(exceptionType)!;
        Action<InventorySnapshot> broken = _ => throw failure;
        var laterCalled = false;
        inventory.Changed += broken;
        inventory.Changed += _ => laterCalled = true;

        var thrown = Assert.Throws(exceptionType, () => inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 1));
        Assert.That(thrown, Is.SameAs(failure));
        Assert.That(laterCalled, Is.False);
        Assert.That(inventory.Revision, Is.EqualTo(1));
        var item = inventory.InventorySnapshot.Slots[0]!;
        Assert.That(inventory.ItemStore.GetLocation(item.Id), Is.EqualTo(new ItemLocation(inventory.ItemContainer.Id, 0)));
        Assert.That(inventory.ItemStore.Publishing, Is.False);
        inventory.Changed -= broken;
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(laterCalled, Is.True);
    }

    [Test]
    public void Disposal_RevokesMutationsAndNewGameHasIndependentEmptyStorage()
    {
        using var inventory = new InventoryController();
        inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, InitialCapacity + 1);
        var before = inventory.InventorySnapshot;
        inventory.Dispose();
        inventory.Dispose();
        Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, Engine, 1), Is.EqualTo(InventoryResult.Disposed));
        Assert.That(inventory.InventorySnapshot, Is.SameAs(before));
        using var nextGame = new InventoryController();
        Assert.That(nextGame.Capacity, Is.EqualTo(InitialCapacity));
        Assert.That(nextGame.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(nextGame.Revision, Is.Zero);
    }

    private static long TotalQuantity(InventorySnapshot snapshot)
    {
        var total = 0L;
        foreach (var entry in snapshot.Occupied) total += entry.Entity.Count;
        return total;
    }
}
