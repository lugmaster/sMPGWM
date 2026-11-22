using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Tests.ItemSystem;

[Category("Godot")]
public sealed class ItemRestorationTests
{
    [Test]
    public void ToolRestorationKeepsPulseCooldownAndDoesNotShareMutableState()
    {
        var store = new ItemStore();
        var container = store.CreateContainer(1);
        Assert.That(store.CreateItems(container, "mining_laser_mk1", 1), Is.EqualTo(InventoryResult.Success));
        var item = store.GetItem(container.Slots[0]!.Value);
        Assert.That(item.ToolRuntimeState!.TryPulse(10, 0.5), Is.True);
        var saved = store.Capture(container);
        Assert.That(item.ToolRuntimeState.TryPulse(40, 0.5), Is.True);
        Assert.That(saved.Slots[0]!.ToolRuntimeState!.Sequence, Is.EqualTo(1));
        var restored = new ItemStore();
        var destination = restored.CreateContainer(1);
        restored.Restore([new(destination, saved)]);
        var tool = restored.GetItem(destination.Slots[0]!.Value).ToolRuntimeState!;
        Assert.That(tool.Sequence, Is.EqualTo(1));
        Assert.That(tool.NextPulseTick, Is.EqualTo(40));
        Assert.That(tool.TryPulse(39, 0.5), Is.False);
        Assert.That(tool.TryPulse(40, 0.5), Is.True);
        Assert.That(saved.Slots[0]!.ToolRuntimeState!.Sequence, Is.EqualTo(1));
    }

    [TestCase("basic_radar")]
    [TestCase("advanced_radar")]
    [TestCase("basic_scanner")]
    public void SensorItemsCreateAndRestoreThroughTheRegisteredCatalogue(string definitionId)
    {
        var store = new ItemStore();
        var container = store.CreateContainer(2);
        Assert.That(store.CreateItems(container, definitionId, 2), Is.EqualTo(InventoryResult.Success));
        var snapshot = store.Capture(container);
        Assert.That(snapshot.Slots[0]!.Id, Is.Not.EqualTo(snapshot.Slots[1]!.Id));

        var restored = new ItemStore();
        var destination = restored.CreateContainer(2);
        restored.Restore(new[] { new ItemContainerRestoration(destination, snapshot) });
        for (var i = 0; i < 2; i++)
        {
            var item = restored.GetItem(destination.Slots[i]!.Value);
            Assert.That(item.Id, Is.EqualTo(snapshot.Slots[i]!.Id));
            Assert.That(item.ItemDefinition, Is.SameAs(GameplayDefinitions.Current.Items.GetById(definitionId)));
            Assert.That(item.Count, Is.EqualTo(1));
            Assert.That(item.WeaponRuntimeState, Is.Null);
            Assert.That(restored.GetLocation(item.Id), Is.EqualTo(new ItemLocation(destination.Id, i)));
        }
    }

    [Test]
    public void RestorePreservesIdentityRevisionLocationsAndReservesFutureIds()
    {
        var definition = GameplayDefinitions.Current.Items.GetById("ion_thruster");
        var highest = checked((long)ItemEntityId.Create().Value + 1000);
        var firstId = new ItemContainerId((ulong)highest - 2);
        var secondId = new ItemContainerId((ulong)highest - 1);
        var itemId = ItemEntityId.FromNetwork(highest);
        var store = new ItemStore();
        var first = store.CreateContainer(2);
        var second = store.CreateContainer(2);
        var published = 0;
        Action observer = () =>
        {
            Assert.That(first.Revision, Is.EqualTo(17));
            Assert.That(second.Revision, Is.EqualTo(9));
            Assert.That(store.GetLocation(itemId), Is.EqualTo(new ItemLocation(firstId, 1)));
            published++;
        };
        first.Changed += observer;
        store.Restore(new[]
        {
            new ItemContainerRestoration(first, new(firstId, 17, 0, new ItemEntity?[] { null, new(itemId, definition, 1) })),
            new ItemContainerRestoration(second, new(secondId, 9, 0, new ItemEntity?[2]))
        });
        Assert.That(first.Id, Is.EqualTo(firstId));
        Assert.That(second.Id, Is.EqualTo(secondId));
        Assert.That(first.Slots[1], Is.EqualTo(itemId));
        Assert.That(published, Is.EqualTo(1));
        Assert.That(ItemEntityId.Create().Value, Is.GreaterThan((ulong)highest));
        var snapshot = store.Capture(first);
        Assert.That(snapshot.Revision, Is.EqualTo(17));
        Assert.That(snapshot.Slots[1]!.Id, Is.EqualTo(itemId));
        Assert.That(snapshot.Slots[1]!.Count, Is.EqualTo(1));
        first.Changed -= observer;
        Assert.That(store.TransferItem(itemId, new(firstId, 1), new(secondId, 0), 17, 9), Is.EqualTo(TransferResult.Success));
        Assert.That(snapshot.Slots[1]!.Id, Is.EqualTo(itemId));
    }

    [Test]
    public void RestoreCanSwapTransientContainerIdsBeforePublication()
    {
        var store = new ItemStore();
        var first = store.CreateContainer(1);
        var second = store.CreateContainer(1);
        var firstId = first.Id;
        var secondId = second.Id;
        store.Restore(new[]
        {
            new ItemContainerRestoration(first, new(secondId, 0, 0, new ItemEntity?[1])),
            new ItemContainerRestoration(second, new(firstId, 0, 0, new ItemEntity?[1]))
        });
        Assert.That(first.Id, Is.EqualTo(secondId));
        Assert.That(second.Id, Is.EqualTo(firstId));
        Assert.That(store.CreateItems(first, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
        Assert.That(store.GetLocation(first.Slots[0]!.Value), Is.EqualTo(new ItemLocation(secondId, 0)));
    }

    [TestCase("duplicate")]
    [TestCase("placement")]
    [TestCase("prepare")]
    public void InvalidRestorePreservesEveryTargetAndRetainedItem(string reason)
    {
        var definition = GameplayDefinitions.Current.Items.GetById("ion_thruster");
        var store = new ItemStore();
        var retained = store.CreateContainer(1);
        Assert.That(store.CreateItems(retained, definition.Id, 1), Is.EqualTo(InventoryResult.Success));
        var retainedItem = retained.Slots[0]!.Value;
        var first = store.CreateContainer(1);
        var second = store.CreateContainer(1, accepts: (_, _, _) => reason != "placement");
        var firstId = first.Id;
        var secondId = second.Id;
        var firstSlots = first.Slots;
        var secondSlots = second.Slots;
        var item = new ItemEntity(ItemEntityId.Create(), definition, 1);
        var other = reason == "duplicate" ? item : new ItemEntity(ItemEntityId.Create(), definition, 1);
        var installs = 0;
        var publications = 0;
        first.PrepareChange = _ => () => installs++;
        if (reason == "prepare") second.PrepareChange = _ => throw new InvalidOperationException("Rejected preparation");
        first.Changed += () => publications++;
        second.Changed += () => publications++;
        var entries = new[]
        {
            new ItemContainerRestoration(first, new(new ItemContainerId(RuntimeIds.Next()), 4, 0, new[] { item })),
            new ItemContainerRestoration(second, new(new ItemContainerId(RuntimeIds.Next()), 5, 0, new[] { other }))
        };
        if (reason == "prepare") Assert.Throws<InvalidOperationException>(() => store.Restore(entries));
        else Assert.Throws<ArgumentException>(() => store.Restore(entries));
        Assert.That(first.Id, Is.EqualTo(firstId));
        Assert.That(second.Id, Is.EqualTo(secondId));
        Assert.That(first.Slots, Is.SameAs(firstSlots));
        Assert.That(second.Slots, Is.SameAs(secondSlots));
        Assert.That(first.Revision, Is.Zero);
        Assert.That(second.Revision, Is.Zero);
        Assert.That(installs, Is.Zero);
        Assert.That(publications, Is.Zero);
        Assert.That(store.GetLocation(retainedItem), Is.EqualTo(new ItemLocation(retained.Id, 0)));
    }

    [Test]
    public void RevisionZeroRestoreRefreshesViewsBeforeAnyObserverReadsThem()
    {
        var store = new ItemStore();
        using var inventory = new sMPGWM.Scripts.InventorySystem.InventoryController(store);
        using var equipment = new sMPGWM.Scripts.EquipmentSystem.EquipmentController(store);
        var oldInventory = inventory.InventorySnapshot;
        var oldEquipment = equipment.EquipmentSnapshot;
        var definition = GameplayDefinitions.Current.Items.GetById("ion_thruster");
        var inventoryItem = new ItemEntity(ItemEntityId.Create(), definition, 1);
        var equippedItem = new ItemEntity(ItemEntityId.Create(), definition, 1);
        var inventorySlots = new ItemEntity?[inventory.Capacity];
        var equipmentSlots = new ItemEntity?[equipment.Definitions.Count];
        inventorySlots[0] = inventoryItem;
        var slot = equipment.FindSlot("engine");
        equipmentSlots[slot] = equippedItem;
        var observations = 0;
        inventory.Changed += _ =>
        {
            Assert.That(equipment.EquipmentSnapshot.Slots[slot]!.Id, Is.EqualTo(equippedItem.Id));
            observations++;
        };
        store.Restore(new[]
        {
            new ItemContainerRestoration(inventory.ItemContainer, new(inventory.ItemContainer.Id, 0, sMPGWM.Scripts.InventorySystem.InventoryController.GrowthChunk, inventorySlots)),
            new ItemContainerRestoration(equipment.ItemContainer, new(equipment.ItemContainer.Id, 0, 0, equipmentSlots))
        });
        Assert.That(observations, Is.EqualTo(1));
        Assert.That(inventory.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(inventoryItem.Id));
        Assert.That(inventory.InventorySnapshot, Is.Not.SameAs(oldInventory));
        Assert.That(equipment.EquipmentSnapshot, Is.Not.SameAs(oldEquipment));
        Assert.That(oldInventory.Slots[0], Is.Null);
        Assert.That(oldEquipment.Slots[slot], Is.Null);
    }
}
