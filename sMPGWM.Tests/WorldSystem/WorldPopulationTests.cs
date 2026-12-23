using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class WorldPopulationTests
{
    [Test]
    public void PlayerSpawnersDistributeJoinsAndApplyTheirLoadoutsOnce()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var first = new PlayerSpawnerDefinition(new Vector2(100, 200), 2, 140, .25f, "starter");
        var second = new PlayerSpawnerDefinition(new Vector2(1000, 200), 1, 160, -.5f, "development");
        var population = new WorldPopulationDefinition(1, [first, second]);
        world.InstallPopulation(population);
        world.InstallPopulation(population);
        for (var peer = 1; peer <= 5; peer++) world.ApproveSpawn(peer, new PlayerStartupData("fighter"));
        Assert.That(world.Players[1].ControlledShip!.GlobalPosition, Is.EqualTo(first.Position(0)));
        Assert.That(world.Players[2].ControlledShip!.GlobalPosition, Is.EqualTo(second.Position(0)));
        Assert.That(world.Players[3].ControlledShip!.GlobalPosition, Is.EqualTo(first.Position(1)));
        Assert.That(world.Players[4].ControlledShip!.GlobalPosition, Is.EqualTo(second.Position(1)));
        Assert.That(world.Players[5].ControlledShip!.GlobalPosition, Is.EqualTo(first.Position(2)));
        var starter = world.Players[1].ControlledShip!;
        var development = world.Players[2].ControlledShip!;
        Assert.That(starter.GlobalRotation, Is.EqualTo(first.Rotation).Within(.0001));
        Assert.That(development.GlobalRotation, Is.EqualTo(second.Rotation).Within(.0001));
        Assert.That(Equipment(starter, "hull")!.DefinitionId, Is.EqualTo("steel_hull"));
        Assert.That(Equipment(development, "hull")!.DefinitionId, Is.EqualTo("steel_alloy_hull"));
        Assert.That(CargoCount(starter, "iron_ore"), Is.Zero);
        Assert.That(CargoCount(development, "iron_ore"), Is.EqualTo(1250));
        for (var tier = 1; tier <= 5; tier++)
        {
            var launcher = "rocket_launcher_mk" + tier;
            Assert.That(CargoCount(starter, launcher), Is.Zero);
            Assert.That(CargoCount(development, launcher), Is.EqualTo(1));
        }
        var inventoryRevision = development.InventoryController.ItemContainer.Revision;
        var itemIdentity = Equipment(development, "hull")!.Id;
        world.ApproveSpawn(2, new PlayerStartupData("fighter"));
        Assert.That(development.InventoryController.ItemContainer.Revision, Is.EqualTo(inventoryRevision));
        Assert.That(Equipment(development, "hull")!.Id, Is.EqualTo(itemIdentity));
        Assert.That(CargoCount(development, "iron_ore"), Is.EqualTo(1250));
    }

    [Test]
    public void PlayerAndAgentSpawnersRejectMixedDefinitions()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        Assert.Throws<KeyNotFoundException>(() => world.InstallPopulation(new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner with { LoadoutId = "alien_fighter" }])));
        Assert.Throws<ArgumentException>(() => world.ApproveSpawn(1, new PlayerStartupData("alien_fighter")));
        Assert.Throws<ArgumentException>(() => world.AgentSpawner.Spawn("fighter", Vector2.Zero, 0, 2));
        Assert.That(world.Entities, Is.Empty);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
    }

    [Test]
    public void StationSpawnersKeepIndependentTimingCapsAndCleanup()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        TestWorldContext.InstallPirateStations(world, 2);
        var left = world.SpaceStations[0];
        var right = world.SpaceStations[1];
        world.StationSpawningPaused = true;
        world.StepAgentSpawners(15);
        Assert.That(world.Entities, Is.Empty);
        world.StationSpawningPaused = false;
        right.Active = false;
        world.StepAgentSpawners(14);
        Assert.That(world.Entities, Is.Empty);
        world.StepAgentSpawners(1);
        Assert.That(ShipsNear(world, left.Position), Is.EqualTo(1));
        Assert.That(ShipsNear(world, right.Position), Is.Zero);
        right.Active = true;
        world.StepAgentSpawners(15);
        Assert.That(ShipsNear(world, left.Position), Is.EqualTo(2));
        Assert.That(ShipsNear(world, right.Position), Is.EqualTo(1));
        world.DamageSpaceStation(left.Id, 1_000_000, 0);
        Assert.That(left.Runtime.Destroyed, Is.True);
        foreach (var ship in world.Entities.Values)
            if (ship.Position.DistanceTo(left.Position) < 1000) ship.ShipRuntime.SetHealthCurrent(0);
        world.StepAgentSpawners(15);
        world.StepAgentSpawners(15);
        Assert.That(ShipsNear(world, left.Position), Is.Zero);
        Assert.That(ShipsNear(world, right.Position), Is.EqualTo(2));
        foreach (var ship in world.Entities.Values)
        {
            Assert.That(ship.Agent!.CaptureState().SquadId, Is.EqualTo(right.Definition.SpawningDefinition!.Spawnings[0].SquadId));
            Assert.That(ship.ShipRuntime.FactionId, Is.EqualTo(right.Definition.FactionId));
            Assert.That(ship.Definition.Enemy!.Weapon.Presentation.Id, Is.EqualTo("laser_standard"));
        }
        world.Clear();
        Assert.That(world.Entities, Is.Empty);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
        world.StepAgentSpawners(15);
        Assert.That(world.Entities, Is.Empty);
    }

    [Test]
    public void StationsReusingASquadIdKeepSeparateSightingsAfterRestore()
    {
        using var source = new TestWorldContext();
        using var restored = new TestWorldContext();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var world = source.GameWorld;
        TestWorldContext.InstallPirateStations(world, 2, stationId: "pirate_station_t1");
        world.StepAgentSpawners(15);
        world.ApproveSpawn(1, new("fighter"));
        var groups = world.CaptureStationSpawners();
        foreach (var ship in world.Entities.Values)
            if (ship.Agent != null) ship.GlobalPosition = new(4000, 0);
        world.Entities[groups[0].Entities[0]].GlobalPosition = new(400, 0);
        world.Players[1].ControlledShip!.GlobalPosition = Vector2.Zero;

        var resumed = restored.GameWorld;
        resumed.RestoreState(world.CaptureState(0, 0));
        var player = resumed.Players[1].ControlledShip!;
        for (var i = 0; i < groups.Length; i++)
        {
            foreach (var id in groups[i].Entities)
            {
                var agent = resumed.Entities[id].Agent!;
                agent.Step(resumed, abilities, 1);
                Assert.That(agent.CaptureState().TargetInstance, Is.EqualTo(i == 0 ? player.ShipInstanceId : Guid.Empty));
            }
        }
    }

    [Test]
    public void PirateStationAddsOneFrigateAtSixtySecondsAndOneDestroyerAtNinety()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1);
        world.StepAgentSpawners(15);
        world.StepAgentSpawners(44);
        Assert.That(world.Entities, Has.Count.EqualTo(2));
        world.StepAgentSpawners(1);
        Assert.That(world.Entities, Has.Count.EqualTo(3));
        Assert.That(world.Entities.Values, Has.Some.Matches<ShipController>(ship => ship.Definition.Id == "alien_frigate_t2"));
        world.StepAgentSpawners(29);
        Assert.That(world.Entities, Has.Count.EqualTo(3));
        world.StepAgentSpawners(1);
        Assert.That(world.Entities, Has.Count.EqualTo(4));
        Assert.That(world.Entities.Values, Has.Some.Matches<ShipController>(ship => ship.Definition.Id == "alien_destroyer_t3"));
        world.StepAgentSpawners(90);
        Assert.That(world.Entities, Has.Count.EqualTo(4));
    }

    [Test]
    public void FighterWavesRespectLiveLimitAndKeepTheirTimerAcrossRestore()
    {
        using var source = new TestWorldContext();
        using var restored = new TestWorldContext();
        var world = source.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1, stationId: "pirate_station_t1");
        world.StepAgentSpawners(11);
        Assert.That(world.Entities, Is.Empty);
        world.StepAgentSpawners(1);
        Assert.That(world.Entities, Has.Count.EqualTo(1));
        world.StepAgentSpawners(12);
        Assert.That(world.Entities, Has.Count.EqualTo(2));
        world.StepAgentSpawners(12);
        Assert.That(world.Entities, Has.Count.EqualTo(2));
        foreach (var ship in world.Entities.Values)
            Assert.That(ship.Definition.Id, Is.EqualTo("alien_fighter"));

        var slots = world.CaptureStationSpawners();
        Assert.That(slots, Has.Length.EqualTo(1));
        var dead = slots[0].Entities[0];
        world.Entities[dead].ShipRuntime.SetHealthCurrent(0);
        world.StepAgentSpawners(1);
        Assert.That(world.Entities.ContainsKey(dead), Is.False);
        Assert.That(world.Entities, Has.Count.EqualTo(2));
        world.StepAgentSpawners(5);
        var state = world.CaptureState(42 * SimulationTiming.StepsPerSecond, 0);
        var resumed = restored.GameWorld;
        resumed.RestoreState(state);
        var loaded = resumed.CaptureStationSpawners();
        Assert.That(loaded, Has.Length.EqualTo(1));
        Assert.That(loaded[0].Entities, Has.Length.EqualTo(2));
        Assert.That(loaded[0].Entities, Is.EqualTo(state.SpaceStations!.Spawners[0].Entities));
        Assert.That(loaded[0].ElapsedMs, Is.EqualTo(5000));
    }

    [Test]
    public void SharedLiveLimitAppliesPerStationAndKeepsBlockedLaunchesReadyAcrossRestore()
    {
        using var source = new TestWorldContext();
        using var restored = new TestWorldContext();
        var world = source.GameWorld;
        TestWorldContext.InstallPirateStations(world, 2, stationId: GameplayTestData.CappedStationId);
        world.StepAgentSpawners(60);
        world.StepAgentSpawners(30);
        var slots = world.CaptureStationSpawners();
        Assert.That(world.Entities, Has.Count.EqualTo(6));
        Assert.That(slots[0].Entities, Has.Length.EqualTo(2));
        Assert.That(slots[1].Entities, Has.Length.EqualTo(1));
        Assert.That(slots[2].Entities, Is.Empty);
        Assert.That(slots[2].ElapsedMs, Is.EqualTo(90000));

        var resumed = restored.GameWorld;
        resumed.RestoreState(world.CaptureState(5400, 0));
        resumed.Entities[slots[1].Entities[0]].ShipRuntime.SetHealthCurrent(0);
        resumed.StepAgentSpawners(0);
        var loaded = resumed.CaptureStationSpawners();
        Assert.That(resumed.Entities, Has.Count.EqualTo(6));
        Assert.That(loaded[1].Entities, Is.Empty);
        Assert.That(loaded[2].Entities, Has.Length.EqualTo(1));
        Assert.That(resumed.Entities[loaded[2].Entities[0]].Definition.Id, Is.EqualTo("alien_destroyer_t3"));
        Assert.That(loaded[4].Entities, Is.EqualTo(slots[4].Entities));
        Assert.That(loaded[5].Entities, Is.Empty);
    }

    [Test]
    public void PartialWaveUsesOnlyTheRemainingStationSlotAndRestartsItsInterval()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1, stationId: GameplayTestData.CappedStationId);
        world.StepAgentSpawners(89);
        var fighters = world.CaptureStationSpawners()[0];
        foreach (var id in fighters.Entities) world.Entities[id].ShipRuntime.SetHealthCurrent(0);
        world.StepAgentSpawners(1);
        Assert.That(world.Entities, Has.Count.EqualTo(2));

        world.StepAgentSpawners(14);
        var slots = world.CaptureStationSpawners();
        Assert.That(world.Entities, Has.Count.EqualTo(3));
        Assert.That(slots[0].Entities, Has.Length.EqualTo(1));
        Assert.That(slots[0].ElapsedMs, Is.Zero);
        world.Entities[slots[2].Entities[0]].ShipRuntime.SetHealthCurrent(0);
        world.StepAgentSpawners(14);
        Assert.That(world.Entities, Has.Count.EqualTo(2));
        world.StepAgentSpawners(1);
        Assert.That(world.CaptureStationSpawners()[0].Entities, Has.Length.EqualTo(2));
    }

    [Test]
    public void RestoreRejectsStationPopulationAboveSharedLimitEvenWhenAllIndividualLimitsFit()
    {
        using var source = new TestWorldContext();
        using var restored = new TestWorldContext();
        var world = source.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1, stationId: GameplayTestData.CappedStationId);
        world.StepAgentSpawners(60);
        var extra = world.AgentSpawner.Spawn("alien_destroyer_t3", Vector2.Zero, 0, 2);
        var state = world.CaptureState(3600, 0);
        var slots = state.SpaceStations!.Spawners;
        slots[2] = slots[2] with { Entities = [extra.EntityId] };
        var error = Assert.Throws<ArgumentException>(() => restored.GameWorld.RestoreState(state));
        Assert.That(error!.Message, Does.Contain("MaxSpawned"));
    }

    [Test]
    public void ShipsInOneWaveReplicateAsDistinctEntities()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        TestWorldContext.InstallPirateStations(host.GameWorld, 1, stationId: GameplayTestData.CappedStationId);
        host.GameWorld.StepAgentSpawners(15);
        var registry = new SessionEntityRegistry();
        using var wire = WorldTopologyCodec.Encode(host.GameWorld.CaptureTopology(), registry.GetOrAdd);
        Assert.That(WorldTopologyCodec.TryRead(wire, registry.Resolve, out var topology), Is.True);
        client.GameWorld.ApplyTopology(topology);
        Assert.That(client.GameWorld.Entities, Has.Count.EqualTo(2));
        foreach (var id in host.GameWorld.Entities.Keys)
            Assert.That(client.GameWorld.Entities[id].Definition.Id, Is.EqualTo("alien_fighter"));
    }

    [Test]
    public void StationSpawnersRestoreTimersAndCountExistingShips()
    {
        using var source = new TestWorldContext();
        using var restored = new TestWorldContext();
        TestWorldContext.InstallPirateStations(source.GameWorld, 1);
        source.GameWorld.StepAgentSpawners(15);
        source.GameWorld.StepAgentSpawners(10);
        var state = source.GameWorld.CaptureState(1500, 0);
        var world = restored.GameWorld;
        world.RestoreState(state);
        world.StepAgentSpawners(4);
        Assert.That(world.Entities, Has.Count.EqualTo(1));
        world.StepAgentSpawners(1);
        Assert.That(world.Entities, Has.Count.EqualTo(2));
        world.StepAgentSpawners(15);
        Assert.That(world.Entities, Has.Count.EqualTo(2));
    }

    [TestCase(3)]
    [TestCase(4)]
    public void StationFighterDeathReachesTheClientBeforeRecycling(int deathTick)
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1);
        world.StepAgentSpawners(15);
        var topology = world.CaptureTopology();
        client.GameWorld.ApplyTopology(topology);
        var id = topology.Entities[0].EntityId;
        var ship = world.Entities[id];
        var explosions = 0;
        client.GameWorld.ExplosionRequested += (_, _) => explosions++;
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = new GameplaySimulation(world, abilities);
        using var publisher = new GameplayDeltaState();
        using var receiver = new GameplayDeltaReceiver();
        var state = new ShipGameplaySyncState();
        void Publish()
        {
            Assert.That(world.Entities.ContainsKey(id), Is.True);
            ship.CaptureGameplaySyncState(state);
            using var rows = new Godot.Collections.Array { publisher.Encode(1, state)! };
            Assert.That(receiver.Apply(rows, client.GameWorld, GameplayDefinitions.Current, _ => id), Is.True);
        }

        Publish();
        for (var tick = 3; tick <= 4; tick++)
        {
            simulation.Step(tick, _ => true, (_, _, _) => { });
            if (tick == deathTick) ship.ShipRuntime.ResolveDamage(1000);
        }
        Publish();
        Assert.That(client.GameWorld.Entities[id].ShipRuntime.IsAlive, Is.False);
        Assert.That(explosions, Is.EqualTo(1));
        simulation.Step(5, _ => true, (_, _, _) => { });
        Assert.That(world.Entities.ContainsKey(id), Is.False);
        client.GameWorld.ApplyTopology(world.CaptureTopology());
        Assert.That(explosions, Is.EqualTo(1));
    }

    [Test]
    public void ClientsCannotInstallPopulationOrCreateInitialContent()
    {
        using var context = new TestWorldContext(authoritative: false);
        Assert.Throws<InvalidOperationException>(() => context.GameWorld.InstallPopulation(
            new WorldPopulationDefinition(1, [DevelopmentWorldFixture.DefaultPlayerSpawner])));
        TestWorldContext.InstallPirateStations(context.GameWorld, 1);
        context.GameWorld.StepAgentSpawners(30);
        Assert.That(context.GameWorld.Entities, Is.Empty);
        Assert.That(context.GameWorld.ItemStore.IsEmpty, Is.True);
    }

    [Test]
    public void InvalidLoadoutReferenceFailsBeforeInstallingPopulation()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var invalid = new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner with { LoadoutId = "missing-loadout" }]);
        Assert.Throws<KeyNotFoundException>(() => world.InstallPopulation(invalid));
        Assert.That(world.Population, Is.Null);
        Assert.That(world.Entities, Is.Empty);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
        Assert.DoesNotThrow(() => world.InstallPopulation(new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner])));
        world.ApproveSpawn(1, new PlayerStartupData("fighter"));
        Assert.That(world.Players, Has.Count.EqualTo(1));
    }

    [Test]
    public void RestoredWorldKeepsInventoryAndSpawnOrigins()
    {
        using var sourceContext = new TestWorldContext();
        using var restoredContext = new TestWorldContext();
        var source = sourceContext.GameWorld;
        var restored = restoredContext.GameWorld;
        var player = new PlayerSpawnerDefinition(new Vector2(1200, 600), 2, 140, .5f, "starter");
        var population = new WorldPopulationDefinition(1, [player]);
        source.InstallPopulation(population);
        source.ApproveSpawn(1, new PlayerStartupData("fighter"));
        var ship = source.Players[1].ControlledShip!;
        Assert.That(source.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "iron_ore", 7),
            Is.EqualTo(InventoryResult.Success));
        var state = source.CaptureState(0, 0);
        restored.RestoreState(state);
        restored.InstallPopulation(population);
        restored.StepAgentSpawners(10);
        Assert.That(restored.Entities, Has.Count.EqualTo(1));
        Assert.That(CargoCount(restored.Players[1].ControlledShip!, "iron_ore"), Is.EqualTo(7));
        Assert.That(restored.Players[1].SpawnOrigin, Is.EqualTo(player.Origin));
        Assert.That(restored.Players[1].SpawnRotation, Is.EqualTo(player.Rotation));
        restored.ApproveSpawn(2, new PlayerStartupData("fighter"));
        Assert.That(restored.Players[2].ControlledShip!.GlobalPosition, Is.EqualTo(player.Position(1)));
        Assert.That(CargoCount(restored.Players[2].ControlledShip!, "iron_ore"), Is.Zero);
        Assert.That(CargoCount(restored.Players[1].ControlledShip!, "iron_ore"), Is.EqualTo(7));
    }

    private static int ShipsNear(GameWorld world, Vector2 position)
    {
        var count = 0;
        foreach (var ship in world.Entities.Values)
            if (ship.GlobalPosition.DistanceTo(position) < 1000) count++;
        return count;
    }

    private static ItemEntity? Equipment(ShipController ship, string slot)
    {
        var equipment = ship.EquipmentController;
        for (var index = 0; index < equipment.Definitions.Count; index++)
            if (equipment.Definitions[index].Key == slot) return equipment.ItemContainer.Entities[index];
        throw new ArgumentException("Unknown slot: " + slot);
    }

    private static long CargoCount(ShipController ship, string id)
    {
        var count = 0L;
        foreach (var item in ship.InventoryController.ItemContainer.Entities)
            if (item?.DefinitionId == id) count += item.Count;
        return count;
    }
}
