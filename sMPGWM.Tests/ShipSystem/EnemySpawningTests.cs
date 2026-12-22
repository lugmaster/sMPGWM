using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ShipSystem;

[Category("Godot")]
public class EnemySpawningTests
{
    [TestCase(-6)]
    [TestCase(6)]
    public void AgentFireAndTrackingLagStrafingTargetsByAQuarterSecond(int strafePerTick)
    {
        using var host = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var target = world.Players[1].ControlledShip!;
        var enemy = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        target.GlobalPosition = new(400, 0);
        var delay = SimulationTiming.MillisecondsToTicks(250);
        for (var tick = 0; tick < delay; tick++)
        {
            enemy.Agent!.Step(world, abilities, tick);
            Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
        }
        enemy.Agent!.Step(world, abilities, delay);
        Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));

        for (var tick = 1; tick <= delay; tick++)
        {
            target.GlobalPosition += new Vector2(0, strafePerTick);
            enemy.Agent.Step(world, abilities, delay + tick);
            Assert.That(enemy.ShipInputState.AimAngle, Is.Zero);
            Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));
        }

        using var resumed = new TestWorldContext();
        resumed.GameWorld.RestoreState(world.CaptureState(2 * delay, 0));
        var restored = resumed.GameWorld.Entities[enemy.EntityId];
        for (var tick = 1; tick <= delay; tick++)
        {
            restored.Agent!.Step(resumed.GameWorld, abilities, 2 * delay + tick);
            Assert.That(restored.ShipInputState.AimAngle, Is.EqualTo(new Vector2(400, tick * strafePerTick).Angle()));
        }
    }

    [Test]
    public void AlienFighterUsesItsMassClassForSteeringAndPatrolBraking()
    {
        using var host = new TestWorldContext();
        var world = host.GameWorld;
        var ship = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        Assert.That(ship.MovementConfiguration.Mass, Is.EqualTo(200));
        ship.Velocity = new Vector2(300, 0);

        // The waypoint is 310 units ahead, between the light and heavy braking thresholds.
        ship.Position = new Vector2(-70, 0);
        ship.Agent!.Step(world);
        Assert.That(ship.ShipInputState.Brake, Is.False);

        ship.SetInput(new(Vector2.Zero, 1, true, false, true, true));
        ship.Simulate(1d / 60);
        Assert.That(ship.GlobalRotation, Is.EqualTo(0.16f).Within(0.000001f));
        Assert.That(ship.Velocity.X, Is.EqualTo(292.25f).Within(0.0001f));

        ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
            ship.MovementConfiguration with { Mass = 540 });
        ship.Restore(new Vector2(-70, 0), 0, new Vector2(300, 0), default);
        ship.Agent!.Step(world);
        Assert.That(ship.ShipInputState.Brake, Is.True);
    }

    [Test]
    public void EnemyReplicasNeedNoItemStateAndOnlyTheHostSpawnsLoot()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        var ship = world.AgentSpawner.Spawn("alien_fighter", new(100, 200), 0, 2);
        var topology = world.CaptureTopology();
        var invalid = new WorldTopology([new(1, 1, ship.EntityId)], topology.Entities);
        Assert.That(invalid.IsValid(), Is.False);
        client.GameWorld.ApplyTopology(topology);
        var replica = client.GameWorld.Entities[ship.EntityId];
        var state = new ShipGameplaySyncState();
        ship.CaptureGameplaySyncState(state);
        Assert.That(replica.ApplyGameplaySyncState(state), Is.True);
        Assert.That(replica.ResolvedShipStats, Is.EqualTo(ship.Definition.Enemy!.Stats));
        Assert.That(replica.ShipRuntime.Energy.Current, Is.EqualTo(20));
        Assert.That(replica.MovementEnabled, Is.True);
        Assert.That(replica.ShipRuntime.ShieldProtectionAvailable, Is.True);
        Assert.That(replica.ShipRuntime.WeaponsAvailable, Is.True);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
        Assert.That(client.GameWorld.ItemStore.IsEmpty, Is.True);
        ship.ShipRuntime.ResolveDamage(1000);
        ship.ShipRuntime.ResolveDamage(1000);
        ship.CaptureGameplaySyncState(state);
        Assert.That(replica.ApplyGameplaySyncState(state), Is.True);
        Assert.That(replica.ShipRuntime.IsAlive, Is.False);
        Assert.That(client.GameWorld.Loot.Drops, Is.Empty);
        Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
        var item = world.ItemStore.GetItem(world.Loot.Drops[0].ItemId);
        Assert.That(item.DefinitionId, Is.EqualTo("iron_ore"));
        Assert.That(item.Count, Is.EqualTo(1));
    }

    [Test]
    public void AutomaticSpawnsLeaveRoomForEveryRemainingPlayer()
    {
        using var host = new TestWorldContext();
        var world = host.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var spawner = world.AgentSpawner;
        spawner.Request = new HostileSpawnRequest("alien_fighter", Vector2.Zero, 0, 2);
        spawner.MaximumSpawnAmount = WorldTopology.MaxEntities;
        spawner.SpawnInterval = 1000;
        var agentLimit = WorldTopology.MaxEntities - MovementWire.MaxPlayers;
        for (var i = 0; i <= agentLimit; i++) spawner.Step(1);
        Assert.That(world.Entities, Has.Count.EqualTo(agentLimit + 1));

        for (var peer = 2; peer <= MovementWire.MaxPlayers; peer++)
        {
            world.ApproveSpawn(peer, new("fighter"));
            spawner.Step(1);
        }
        Assert.That(world.Entities, Has.Count.EqualTo(WorldTopology.MaxEntities));
        Assert.That(world.CaptureTopology().IsValid(), Is.True);
    }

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
            spawner.Request = new HostileSpawnRequest("alien_fighter", new Vector2(640, 200), 0, 2);
            spawner.Step(1);
            Assert.That(world.Entities, Is.Empty);
            spawner.Step(1);
            ShipController ship = null!;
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
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(20));
            Assert.That(ship.Visible, Is.True);
            Assert.That(world.Loot.Drops, Has.Count.EqualTo(1));
            ship.ShipRuntime.SetHealthCurrent(0);
            Assert.That(world.Loot.Drops, Has.Count.EqualTo(2));
        }
        finally { world.Free(); }
    }

    [Test]
    public void AgentProgressSurvivesRestorationWithoutItemContainers()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        try
        {
            var ship = world.AgentSpawner.Spawn(GameplayTestData.SupportFighterId, Vector2.Zero, 0, 2);
            Assert.That(world.ItemStore.IsEmpty, Is.True);
            ship.Position = new Vector2(240, 0);
            ship.Agent!.Step(world);
            var agentState = ship.Agent.CaptureState();
            Assert.That(agentState.Waypoint, Is.EqualTo(1));
            using var abilities = new AbilityRuntime(GameplayTestData.Load());
            ship.ShipRuntime.CommitConfiguration(1);
            ship.Agent.Step(world, abilities, 1);
            var saved = world.CaptureState(1, abilities.CaptureSequence());
            Assert.That(saved.Ships[0].Equipment, Is.Null);
            Assert.That(saved.Ships[0].Inventory, Is.Null);
            Assert.That(saved.Ships[0].Runtime.EnergyCurrent, Is.EqualTo(15));
            Assert.That(saved.Ships[0].AbilitySelection, Is.Empty);
            restored.RestoreState(saved);
            var replica = restored.Entities[ship.EntityId];
            Assert.That(restored.ItemStore.IsEmpty, Is.True);
            Assert.That(replica.ShipRuntime.Energy.Current, Is.EqualTo(15));
            Assert.That(replica.Agent!.ControlledShip, Is.SameAs(replica));
            Assert.That(replica.Agent.CaptureState(), Is.EqualTo(agentState));
            Assert.That(replica.ShipRuntime.IsEnemyAbilityOnCooldown("shieldCapacityBoost", 1800), Is.True);
            Assert.That(replica.ShipRuntime.IsEnemyAbilityOnCooldown("shieldCapacityBoost", 1801), Is.False);
        }
        finally { world.Free(); restored.Free(); }
    }

    [Test]
    public void AgentCleanupLeavesPlayerContainersAlone()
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
