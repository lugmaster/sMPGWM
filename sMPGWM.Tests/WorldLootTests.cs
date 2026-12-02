using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class WorldLootTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void PublicationFailureKeepsDropConsistentWithCommittedInventory(bool partial)
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        var inventory = store.CreateContainer(1);
        if (partial) store.CreateItems(inventory, "iron_ore", 23);
        loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
        var drop = loot.Drops[0];
        var revision = loot.Revision;
        inventory.Changed += () => throw new InvalidOperationException("Subscriber failed after commit");
        Assert.Throws<InvalidOperationException>(() => loot.Collect(drop.Id, inventory));
        Assert.That(loot.Revision, Is.GreaterThan(revision));
        Assert.That(store.GetItem(inventory.Slots[0]!.Value).Count, Is.EqualTo(partial ? 25 : 10));
        if (partial)
        {
            Assert.That(loot.Drops.Count, Is.EqualTo(1));
            Assert.That(store.GetItem(drop.ItemId).Count, Is.EqualTo(8));
            Assert.That(drop.Revision, Is.EqualTo(2));
        }
        else
        {
            Assert.That(loot.Drops, Is.Empty);
            Assert.That(loot.Collect(drop.Id, inventory), Is.Zero);
        }
    }

    [Test]
    public void ReplicaContainerCollisionUsesLocalStorageAndRetainsRemoteIdentityAcrossDeltas()
    {
        var hostStore = new ItemStore();
        using var host = new WorldLootStore(hostStore);
        Assert.That(host.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Right), Is.True);
        var clientStore = new ItemStore();
        using var client = new WorldLootStore(clientStore);
        var inventory = clientStore.CreateContainer(1);
        Assert.That(clientStore.CreateItems(inventory, "graphite_raw", 5), Is.EqualTo(InventoryResult.Success));
        var inventoryItem = inventory.Slots[0]!.Value;
        var authoritative = host.Capture()[0];
        authoritative = authoritative with { Items = new ItemContainerState(inventory.Id, authoritative.Items.Revision, 0, authoritative.Items.Slots) };
        Assert.That(client.ApplySnapshot([authoritative]), Is.True);
        var local = client.Drops[0].Container;
        Assert.That(local.Id, Is.Not.EqualTo(inventory.Id));
        Assert.That(client.Capture()[0].Items.Id, Is.EqualTo(inventory.Id));
        Assert.That(clientStore.GetItem(inventoryItem).Count, Is.EqualTo(5));
        var moved = authoritative with { Position = Vector2.Right * 3, Revision = authoritative.Revision + 1 };
        Assert.That(client.ApplyChanges([moved], []), Is.True);
        Assert.That(client.Drops[0].Container, Is.SameAs(local));
        Assert.That(client.Drops[0].Position, Is.EqualTo(moved.Position));
        var smallerItem = new ItemEntity(authoritative.Items.Slots[0]!.Id, authoritative.Items.Slots[0]!.ItemDefinition, 4);
        var partial = moved with { Revision = moved.Revision + 1,
            Items = new ItemContainerState(inventory.Id, moved.Items.Revision + 1, 0, [smallerItem]) };
        Assert.That(client.ApplyChanges([partial], []), Is.True);
        Assert.That(clientStore.GetItem(client.Drops[0].ItemId).Count, Is.EqualTo(4));
        Assert.That(client.Capture()[0].Items.Id, Is.EqualTo(inventory.Id));
        Assert.That(client.ApplyChanges([], [authoritative.Id]), Is.True);
        Assert.That(client.Drops, Is.Empty);
        Assert.That(clientStore.GetItem(inventoryItem).Count, Is.EqualTo(5));
    }

    [Test]
    public void DropsUseDistinctStacksRespectLimitsAndConservePartialPickups()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        var inventory = store.CreateContainer(1);
        Assert.That(store.CreateItems(inventory, "iron_ore", 23), Is.EqualTo(InventoryResult.Success));
        Assert.That(loot.Spawn("iron_ore", 65, Vector2.Zero, Vector2.Right), Is.True);
        Assert.That(loot.Drops.Count, Is.EqualTo(3));
        var identities = new HashSet<ItemEntityId>();
        foreach (var drop in loot.Drops) Assert.That(identities.Add(drop.ItemId), Is.True);
        var id = loot.Drops[0].Id;
        Assert.That(loot.Collect(id, inventory), Is.EqualTo(2));
        Assert.That(store.GetItem(loot.Drops[0].ItemId).Count, Is.EqualTo(23));
        Assert.That(loot.Collect(id, inventory), Is.Zero);
        var second = store.CreateContainer(1);
        Assert.That(loot.Collect(id, second), Is.EqualTo(23));
        Assert.That(loot.Collect(id, inventory), Is.Zero);
        var total = store.GetItem(inventory.Slots[0]!.Value).Count + store.GetItem(second.Slots[0]!.Value).Count;
        foreach (var drop in loot.Drops) total += store.GetItem(drop.ItemId).Count;
        Assert.That(total, Is.EqualTo(88));
    }

    [Test]
    public void FailedTransactionPreservesOreAndDropRevision()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
        var inventory = store.CreateContainer(1);
        inventory.PrepareChange = _ => throw new InvalidOperationException("Reject");
        var revision = loot.Revision;
        Assert.That(loot.Collect(loot.Drops[0].Id, inventory), Is.Zero);
        Assert.That(store.GetItem(loot.Drops[0].ItemId).Count, Is.EqualTo(10));
        Assert.That(loot.Revision, Is.EqualTo(revision));
        Assert.That(inventory.Slots[0], Is.Null);
    }

    [Test]
    public void GrowingInventoryAndCompetingCollectorsNeverDuplicate()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        loot.Spawn("iron_ore", 25, Vector2.Zero, Vector2.Zero);
        var a = store.CreateContainer(0, 1);
        var b = store.CreateContainer(1);
        var id = loot.Drops[0].Id;
        Assert.That(loot.Collect(id, a), Is.EqualTo(25));
        Assert.That(loot.Collect(id, b), Is.Zero);
        Assert.That(loot.Drops, Is.Empty);
        Assert.That(store.GetItem(a.Slots[0]!.Value).Count, Is.EqualTo(25));
    }

    [Test]
    public void RestoreRetainsIdentityPositionDriftAndInventoryOwnership()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            Assert.That(world.SpawnResourceLoot("iron_ore", 65, new(100, 20), Vector2.Up), Is.True);
            world.Loot.Advance(0.5);
            var rows = world.Loot.Capture();
            restored.RestoreState(world.CaptureState(30, 0));
            Assert.That(restored.Loot.Drops.Count, Is.EqualTo(rows.Length));
            var capturedAgain = restored.Loot.Capture();
            for (var i = 0; i < rows.Length; i++) Assert.That(capturedAgain[i].Items.Id, Is.EqualTo(rows[i].Items.Id));
            for (var i = 0; i < rows.Length; i++)
            {
                var drop = restored.Loot.Drops[i];
                Assert.That(drop.Id, Is.EqualTo(rows[i].Id));
                Assert.That(drop.Position, Is.EqualTo(rows[i].Position));
                Assert.That(drop.Drift, Is.EqualTo(rows[i].Drift));
                Assert.That(restored.ItemStore.GetLocation(drop.ItemId).ContainerId, Is.EqualTo(drop.Container.Id));
            }
        }
        finally { world.Clear(); world.Free(); restored.Clear(); restored.Free(); }
    }

    [Test]
    public void InvalidReplicaOwnershipDoesNotDiscardExistingLoot()
    {
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
        var original = loot.Capture();
        var player = store.CreateContainer(1);
        store.CreateItems(player, "iron_ore", 10);
        var bad = original[0] with { Items = new ItemContainerState(original[0].Items.Id, 2, 0,
            new[] { store.GetItem(player.Slots[0]!.Value) }) };
        Assert.That(loot.ApplySnapshot(new[] { bad }), Is.False);
        Assert.That(loot.Drops[0].ItemId, Is.EqualTo(original[0].Items.Slots[0]!.Id));
        Assert.That(store.GetItem(loot.Drops[0].ItemId).Count, Is.EqualTo(10));
    }
}
