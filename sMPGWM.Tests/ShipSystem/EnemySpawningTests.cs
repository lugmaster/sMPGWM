using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public class EnemySpawningTests
{
    [Test]
    public void FixturePublishesCompleteShipOnceAndRestoresWithoutReseeding()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        try
        {
            var announcements = 0;
            world.EntitySpawned += ship =>
            {
                announcements++;
                Assert.That(ship.Runtime.FactionId, Is.EqualTo(2));
                Assert.That(ship.ControllingPlayer, Is.Null);
                Assert.That(ship.Agent!.ControlledShip, Is.SameAs(ship));
                Assert.That(ship.Inventory, Is.Not.Null);
                Assert.That(ship.Inventory.Items, Is.SameAs(world.Items));
                Assert.That(ship.Inventory.Container.Entities, Is.All.Null);
                var equipped = 0;
                foreach (var item in ship.Equipment.Container.Entities) if (item != null) equipped++;
                Assert.That(equipped, Is.EqualTo(7));
                Assert.That(ship.Position, Is.EqualTo(new Vector2(640, 100)).Or.EqualTo(new Vector2(640, 300)));
                Assert.That(ship.Agent.SquadId, Is.EqualTo(1));
                Assert.That(ship.Velocity, Is.EqualTo(Vector2.Zero));
            };
            var fixture = new DevelopmentSpawningFixture();
            world.Spawning.Apply(fixture);
            world.Spawning.Apply(fixture);
            world.Spawning.Apply(new DevelopmentSpawningFixture());
            Assert.That(announcements, Is.EqualTo(2));
            Assert.That(world.Players, Is.Empty);
            restored.RestoreState(world.CaptureState(0, 0));
            restored.Spawning.Apply(new DevelopmentSpawningFixture());
            Assert.That(restored.Entities.Count, Is.EqualTo(2));
            foreach (var ship in restored.Entities.Values)
            {
                Assert.That(ship.Inventory.Container.Entities, Is.All.Null);
                Assert.That(ship.Agent!.ControlledShip, Is.SameAs(ship));
                Assert.That(ship.Agent.SquadId, Is.EqualTo(1));
            }
            world.Clear();
            restored.Clear();
            Assert.That(world.Items.IsEmpty, Is.True);
            Assert.That(restored.Items.IsEmpty, Is.True);
        }
        finally { world.Free(); restored.Free(); }
    }

    [Test]
    public void ReplicaCannotExecuteHostSpawn()
    {
        var world = new GameWorld();
        try
        {
            world.Spawning.Apply(new DevelopmentSpawningFixture());
            Assert.That(world.Entities, Is.Empty);
            Assert.Throws<InvalidOperationException>(() => world.SpawnHostileShip("alien_fighter", Vector2.Zero, 0, 2));
        }
        finally { world.Free(); }
    }

    [Test]
    public void HostileInventoryAndAgentProgressSurviveRestoration()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        try
        {
            var ship = world.Spawning.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            Assert.That(world.Items.CreateItems(ship.Inventory.Container, "mock_standard_engine", 1), Is.EqualTo(InventoryResult.Success));
            var item = ship.Inventory.Snapshot.Slots[0]!;
            ship.Position = new Vector2(240, 0);
            ship.Agent!.Step(world);
            var agentState = ship.Agent.CaptureState();
            Assert.That(agentState.Waypoint, Is.EqualTo(1));
            restored.RestoreState(world.CaptureState(0, 0));
            var replica = restored.Entities[ship.EntityId];
            Assert.That(replica.Inventory.Snapshot.Slots[0]!.Id, Is.EqualTo(item.Id));
            Assert.That(replica.Agent!.ControlledShip, Is.SameAs(replica));
            Assert.That(replica.Agent.CaptureState(), Is.EqualTo(agentState));
        }
        finally { world.Free(); restored.Free(); }
    }

    [Test]
    public void PlayerAndAgentBindingsAreExclusiveAndContainersStayWithShips()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var player = world.Players[1];
            var original = player.ControlledShip!;
            var hostile = world.Spawning.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var agent = hostile.Agent!;
            var inventory = original.Inventory;
            Assert.That(world.Items.CreateItems(inventory.Container, "mock_standard_engine", 1), Is.EqualTo(InventoryResult.Success));
            var item = inventory.Snapshot.Slots[0]!;
            player.AssignShip(hostile);
            Assert.That(agent.ControlledShip, Is.Null);
            Assert.That(hostile.Agent, Is.Null);
            Assert.That(player.Inventory, Is.SameAs(hostile.Inventory));
            Assert.That(inventory.Snapshot.Slots[0]!.Id, Is.EqualTo(item.Id));
            agent.AssignShip(hostile);
            Assert.That(player.ControlledShip, Is.Null);
            Assert.That(player.Inventory, Is.Null);
            Assert.That(hostile.ControllingPlayer, Is.Null);
            Assert.That(hostile.Agent, Is.SameAs(agent));
            world.DestroyEntity(hostile.EntityId);
            Assert.That(agent.ControlledShip, Is.Null);
            Assert.Throws<ObjectDisposedException>(() => agent.AssignShip(original));
            world.Clear();
            Assert.That(world.Items.IsEmpty, Is.True);
        }
        finally { world.Free(); }
    }

    [Test]
    public void FailedFixtureEntryRollsBackAndRetryResumesAfterCompletedEntries()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var fail = true;
            var publications = 0;
            ItemEntityId failedItem = default;
            world.EntitySpawned += _ => publications++;
            var fixture = new SpawningFixture("retry-test",
            [
                new("alien_fighter", Vector2.Zero, 0, 2, AlienFighterLoadout.Equip),
                new("alien_fighter", Vector2.One, 0, 2, (loadout, inventory) =>
                {
                    AlienFighterLoadout.Equip(loadout, inventory);
                    if (!fail) return;
                    failedItem = loadout.Equipment.Snapshot.Slots[loadout.Equipment.FindSlot("engine")]!.Id;
                    throw new InvalidOperationException("Reject construction.");
                })
            ]);
            Assert.Throws<InvalidOperationException>(() => world.Spawning.Apply(fixture));
            Assert.That(world.Entities, Has.Count.EqualTo(1));
            Assert.That(publications, Is.EqualTo(1));
            Assert.Throws<KeyNotFoundException>(() => world.Items.GetItem(failedItem));
            fail = false;
            world.Spawning.Apply(fixture);
            world.Spawning.Apply(fixture);
            Assert.That(world.Entities, Has.Count.EqualTo(2));
            Assert.That(publications, Is.EqualTo(2));
            world.Clear();
            Assert.That(world.Items.IsEmpty, Is.True);
        }
        finally { world.Free(); }
    }

    [Test]
    public void DirectShipFreeRemovesWorldEntityAndDisposesItsAgent()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var ship = world.Spawning.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var agent = ship.Agent!;
            ship.Free();
            Assert.That(world.Entities, Is.Empty);
            Assert.That(world.Items.IsEmpty, Is.True);
            Assert.That(agent.ControlledShip, Is.Null);
            var replacement = world.Spawning.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            Assert.Throws<ObjectDisposedException>(() => agent.AssignShip(replacement));
        }
        finally { world.Free(); }
    }

    [Test]
    public void FixtureWaitsForCapacityAndResumesWithoutRepeatingCompletedEntries()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var requests = new HostileSpawnRequest[WorldTopology.MaxEntities + 1];
            for (var i = 0; i < requests.Length; i++)
                requests[i] = new("alien_fighter", new Vector2(i, 0), 0, 2, static (_, _) => { });
            var fixture = new SpawningFixture("capacity-test", requests);
            world.Spawning.Apply(fixture);
            Assert.That(world.Entities, Has.Count.EqualTo(WorldTopology.MaxEntities));
            Assert.Throws<InvalidOperationException>(() => world.Spawning.Spawn(requests[0]));
            string? removed = null;
            foreach (var ship in world.Entities.Values) { removed = ship.EntityId; break; }
            world.DestroyEntity(removed!);
            world.Spawning.Apply(fixture);
            Assert.That(world.Entities, Has.Count.EqualTo(WorldTopology.MaxEntities));
            var lastFound = false;
            foreach (var ship in world.Entities.Values)
                if (ship.Position == requests[^1].Position) lastFound = true;
            Assert.That(lastFound, Is.True);
            world.Clear();
            world.Spawning.Apply(fixture);
            Assert.That(world.Entities, Is.Empty);
        }
        finally { world.Free(); }
    }
}
