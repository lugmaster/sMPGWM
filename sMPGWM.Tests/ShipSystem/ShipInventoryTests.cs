using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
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
            Guid.NewGuid().ToString("N"), Vector2.Zero, 0, Vector2.Zero, store, authoritative);
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(ship);
        try
        {
            AssertEmptyInventory(ship, store);
            var inventory = ship.EntityInventory;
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
                Assert.That(source.Entities[entity].EntityInventory, Is.Not.SameAs(source.Players[1].Inventory));

            var topology = source.CaptureTopology();
            replica.ApplyTopology(topology);
            AssertEmptyInventory(replica.Entities[entity], replica.Items);
            var replicaInventory = replica.Entities[entity].EntityInventory;
            replica.ApplyTopology(topology);
            Assert.That(replica.Entities[entity].EntityInventory, Is.SameAs(replicaInventory));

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
    public void RestorationReservesSavedIdsBeforeCreatingEmptyShipInventory()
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
            Assert.That(restored.Entities[entity].EntityInventory.Container.Id.Value, Is.GreaterThan(savedId.Value));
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

    private static void AssertEmptyInventory(ShipController ship, ItemStore store)
    {
        Assert.That(ship.EntityInventory, Is.Not.Null);
        Assert.That(ship.EntityInventory.Items, Is.SameAs(store));
        Assert.That(ship.EntityInventory.Container.Entities, Is.All.Null);
    }
}
