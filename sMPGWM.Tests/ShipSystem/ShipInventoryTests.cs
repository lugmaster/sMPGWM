using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public class ShipInventoryTests
{
    [TestCase("fighter", true)]
    [TestCase("fighter", false)]
    [TestCase("alien_fighter", true)]
    [TestCase("alien_fighter", false)]
    public void FactoryCreatesEmptyInventoryIndependentOfDefinitionAndAuthority(string definition, bool authoritative)
    {
        var store = new ItemStore();
        var ship = ShipFactory.Create(GameplayDefinitions.Current.Ships.GetById(definition),
            Guid.NewGuid().ToString("N"), Vector2.Zero, 0, Vector2.Zero, store, authoritative, null);
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(ship);
        try
        {
            AssertEmptyInventory(ship, store);
            var inventory = ship.Inventory;
            Assert.That(ship.CreateInventory(), Is.SameAs(inventory));
            Assert.That(ship.CreateInventory(), Is.SameAs(inventory));
        }
        finally { ship.Free(); }
        Assert.That(store.IsEmpty, Is.True);
    }

    [TestCase("fighter", true)]
    [TestCase("fighter", false)]
    [TestCase("alien_fighter", true)]
    [TestCase("alien_fighter", false)]
    public void PlayerAndWorldShipsKeepEmptyInventoriesThroughTopologyAndRestoration(string definition, bool playerOwned)
    {
        var source = new GameWorld { AuthoritativeItems = true };
        var replica = new GameWorld();
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(source);
        root.AddChild(replica);
        root.AddChild(restored);
        var entity = Guid.NewGuid().ToString("N");
        try
        {
            if (playerOwned)
                source.Spawn(new ShipSpawnRecord(1, entity, definition, Vector2.Zero, 0, Vector2.Zero));
            else
                source.SpawnEntity(new EntitySpawnRecord(entity, definition, Vector2.Zero, 0, Vector2.Zero));
            AssertEmptyInventory(source.Entities[entity], source.Items);
            if (playerOwned)
                Assert.That(source.Entities[entity].Inventory, Is.SameAs(source.Players[1].Inventory));

            var topology = source.CaptureTopology();
            replica.ApplyTopology(topology);
            AssertEmptyInventory(replica.Entities[entity], replica.Items);
            var replicaInventory = replica.Entities[entity].Inventory;
            replica.ApplyTopology(topology);
            Assert.That(replica.Entities[entity].Inventory, Is.SameAs(replicaInventory));

            restored.RestoreState(source.CaptureState(0, 0));
            AssertEmptyInventory(restored.Entities[entity], restored.Items);
            source.Clear();
            replica.Clear();
            restored.Clear();
            Assert.That(source.Items.IsEmpty, Is.True);
            Assert.That(replica.Items.IsEmpty, Is.True);
            Assert.That(restored.Items.IsEmpty, Is.True);
        }
        finally
        {
            source.Free();
            replica.Free();
            restored.Free();
        }
    }

    [Test]
    public void RestorationPreservesBothContainerIdentities()
    {
        var source = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(source);
        root.AddChild(restored);
        try
        {
            var entity = Guid.NewGuid().ToString("N");
            source.SpawnEntity(new EntitySpawnRecord(entity, "fighter", Vector2.Zero, 0, Vector2.Zero));
            var captured = source.CaptureState(0, 0);
            var ship = captured.Ships[0];
            source.Clear();

            // A fresh ship allocates equipment, then inventory; this saved ID would occupy the latter.
            var savedId = new ItemContainerId(RuntimeIds.Next() + 2);
            var equipment = new ItemContainerState(savedId, ship.Equipment.Revision,
                ship.Equipment.GrowthChunk, ship.Equipment.Slots);
            var saved = new RestoredWorldState(0, 0, 0, [ship with { Equipment = equipment }], []);

            Assert.DoesNotThrow(() => restored.RestoreState(saved));
            Assert.That(restored.Entities[entity].Equipment.Container.Id, Is.EqualTo(savedId));
            Assert.That(restored.Entities[entity].Inventory.Container.Id, Is.EqualTo(ship.Inventory.Id));
            AssertEmptyInventory(restored.Entities[entity], restored.Items);
            restored.Clear();
            Assert.That(source.Items.IsEmpty, Is.True);
            Assert.That(restored.Items.IsEmpty, Is.True);
        }
        finally
        {
            source.Free();
            restored.Free();
        }
    }

    [Test]
    public void ShipSwitchingChangesContainersWithoutTransferringContents()
    {
        var store = new ItemStore();
        var definition = GameplayDefinitions.Current.Ships.GetById("fighter");
        using var player = new PlayerSession { ControllingPeerId = 1 };
        using var agent = new HostileShipAgent(Vector2.Zero);
        var first = ShipFactory.Create(definition, "first", Vector2.Zero, 0, Vector2.Zero, store, true);
        var second = ShipFactory.Create(definition, "second", Vector2.One, 0, Vector2.Zero, store, true);
        try
        {
            Assert.That(player.Inventory, Is.Null);
            Assert.That(store.CreateItems(first.Inventory.Container, "mock_standard_engine", 1), Is.EqualTo(InventoryResult.Success));
            Assert.That(store.CreateItems(second.Inventory.Container, "mock_standard_consumable", 2), Is.EqualTo(InventoryResult.Success));
            var firstItem = first.Inventory.Snapshot.Slots[0]!;
            var secondItem = second.Inventory.Snapshot.Slots[0]!;
            player.AssignShip(first);
            Assert.That(player.Inventory, Is.SameAs(first.Inventory));
            player.AssignShip(second);
            Assert.That(player.Inventory, Is.SameAs(second.Inventory));
            Assert.That(store.GetLocation(firstItem.Id).ContainerId, Is.EqualTo(first.Inventory.Container.Id));
            Assert.That(store.GetLocation(secondItem.Id).ContainerId, Is.EqualTo(second.Inventory.Container.Id));
            agent.AssignShip(second);
            Assert.That(player.ControlledShip, Is.Null);
            Assert.That(player.Inventory, Is.Null);
            Assert.That(agent.ControlledShip, Is.SameAs(second));
            Assert.That(second.ControllingPlayer, Is.Null);
            player.AssignShip(second);
            Assert.That(agent.ControlledShip, Is.Null);
            Assert.That(second.Agent, Is.Null);
            player.Dispose();
            Assert.That(second.Inventory.Snapshot.Slots[0]!.Id, Is.EqualTo(secondItem.Id));
            Assert.That(second.ControllingPlayer, Is.Null);
        }
        finally { first.Free(); second.Free(); }
        Assert.That(store.IsEmpty, Is.True);
    }

    private static void AssertEmptyInventory(ShipController ship, ItemStore store)
    {
        Assert.That(ship.Inventory, Is.Not.Null);
        Assert.That(ship.Inventory.Items, Is.SameAs(store));
        Assert.That(ship.Inventory.Container.Entities, Is.All.Null);
    }
}
