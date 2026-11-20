using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.LoadoutSystem;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public class EnemySpawningTests
{
    [Test]
    public void SpawnerCapsPopulationAndRecyclesDeadShipsWithinRadius()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        try
        {
            var spawner = world.AgentSpawner;
            spawner.MaximumSpawnAmount = 1;
            spawner.SpawnInterval = 2000;
            spawner.Radius = 50;
            spawner.Request = new HostileSpawnRequest("alien_fighter", new Vector2(640, 200), 0, 2, new AlienFighterLoadout());
            spawner.Step(1);
            Assert.That(world.Entities, Is.Empty);
            spawner.Step(1);
            sMPGWM.Scripts.ShipSystem.ShipController ship = null!;
            foreach (var entity in world.Entities.Values) ship = entity;
            var identity = ship.EntityId;
            Assert.That(ship.GlobalPosition.DistanceTo(spawner.Request.Position), Is.LessThanOrEqualTo(50));
            spawner.Step(0.5);
            Assert.That(world.Entities.Count, Is.EqualTo(1));
            ship.ShipRuntime.SetHealthCurrent(0);
            spawner.Step(0);
            Assert.That(world.Entities, Is.Empty);
            Assert.That(ship.Visible, Is.False);
            spawner.Step(1.5);
            Assert.That(world.Entities[ship.EntityId], Is.SameAs(ship));
            Assert.That(ship.EntityId, Is.Not.EqualTo(identity));
            Assert.That(ship.ShipRuntime.IsAlive, Is.True);
            Assert.That(ship.Visible, Is.True);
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
            var ship = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            Assert.That(world.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
            var item = ship.InventoryController.InventorySnapshot.Slots[0]!;
            ship.Position = new Vector2(240, 0);
            ship.Agent!.Step(world);
            var agentState = ship.Agent.CaptureState();
            Assert.That(agentState.Waypoint, Is.EqualTo(1));
            Assert.That(ship.AbilitySelection.Entries, Has.Count.EqualTo(1));
            ship.AbilitySelection.Replace(Array.Empty<AbilitySelectionEntry>());
            restored.RestoreState(world.CaptureState(0, 0));
            var replica = restored.Entities[ship.EntityId];
            Assert.That(replica.InventoryController.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(item.Id));
            Assert.That(replica.Agent!.ControlledShip, Is.SameAs(replica));
            Assert.That(replica.Agent.CaptureState(), Is.EqualTo(agentState));
            Assert.That(replica.AbilitySelection.Entries, Is.Empty);
            Assert.That(replica.AbilitySet.Contains("shieldCapacityBoost"), Is.True);
        }
        finally { world.Free(); restored.Free(); }
    }

    [Test]
    public void PlayerAndAgentShipsKeepTheirContainersAndReleaseOnCleanup()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var player = world.Players[1];
            var original = player.ControlledShip!;
            var hostile = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var agent = hostile.Agent!;
            var inventory = original.InventoryController;
            Assert.That(world.ItemStore.CreateItems(inventory.ItemContainer, "ion_thruster", 1), Is.EqualTo(InventoryResult.Success));
            var item = inventory.InventorySnapshot.Slots[0]!;
            Assert.That(player.ControlledShip, Is.SameAs(original));
            Assert.That(player.InventoryController, Is.SameAs(inventory));
            Assert.That(inventory.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(item.Id));
            agent.AssignShip(hostile);
            Assert.That(agent.ControlledShip, Is.SameAs(hostile));
            Assert.That(hostile.ControllingPlayer, Is.Null);
            Assert.That(hostile.Agent, Is.SameAs(agent));
            world.DestroyEntity(hostile.EntityId);
            Assert.That(agent.ControlledShip, Is.Null);
            Assert.Throws<ObjectDisposedException>(() => agent.AssignShip(original));
            world.Clear();
            Assert.That(world.ItemStore.IsEmpty, Is.True);
        }
        finally { world.Free(); }
    }



    [Test]
    public void DirectShipFreeRemovesWorldEntityAndDisposesItsAgent()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var ship = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var agent = ship.Agent!;
            ship.Free();
            Assert.That(world.Entities, Is.Empty);
            Assert.That(world.ItemStore.IsEmpty, Is.True);
            Assert.That(agent.ControlledShip, Is.Null);
            var replacement = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            Assert.Throws<ObjectDisposedException>(() => agent.AssignShip(replacement));
        }
        finally { world.Free(); }
    }


}
