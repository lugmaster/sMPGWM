using Godot;
using sMPGWM.Scripts.ItemSystem;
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
        var population = new WorldPopulationDefinition(1, [first, second], []);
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
        Assert.That(Equipment(starter, "engine")!.DefinitionId, Is.EqualTo("ion_thruster"));
        Assert.That(Equipment(development, "engine")!.DefinitionId, Is.EqualTo("impuls_thruster"));
        Assert.That(CargoCount(starter, "iron_ore"), Is.Zero);
        Assert.That(CargoCount(development, "iron_ore"), Is.EqualTo(1250));
        for (var tier = 1; tier <= 5; tier++)
        {
            var launcher = "rocket_launcher_mk" + tier;
            Assert.That(CargoCount(starter, launcher), Is.Zero);
            Assert.That(CargoCount(development, launcher), Is.EqualTo(1));
        }
        var inventoryRevision = development.InventoryController.ItemContainer.Revision;
        var itemIdentity = Equipment(development, "engine")!.Id;
        world.ApproveSpawn(2, new PlayerStartupData("fighter"));
        Assert.That(development.InventoryController.ItemContainer.Revision, Is.EqualTo(inventoryRevision));
        Assert.That(Equipment(development, "engine")!.Id, Is.EqualTo(itemIdentity));
        Assert.That(CargoCount(development, "iron_ore"), Is.EqualTo(1250));
    }

    [Test]
    public void PlayerAndAgentSpawnersRejectMixedDefinitions()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        Assert.Throws<KeyNotFoundException>(() => world.InstallPopulation(new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner with { LoadoutId = "alien_fighter" }], [])));
        Assert.Throws<ArgumentException>(() => world.InstallPopulation(new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner], [new("fighter", Vector2.Zero, 0, 2, 1, 1, 1000, 0)])));
        Assert.Throws<ArgumentException>(() => world.ApproveSpawn(1, new PlayerStartupData("alien_fighter")));
        Assert.Throws<ArgumentException>(() => world.AgentSpawner.Spawn("fighter", Vector2.Zero, 0, 2));
        Assert.That(world.Entities, Is.Empty);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
    }

    [Test]
    public void MultipleAgentSpawnersKeepIndependentTimingCapsAndCleanup()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var left = new Vector2(-1000, 0);
        var right = new Vector2(1000, 0);
        world.InstallPopulation(new WorldPopulationDefinition(1, [DevelopmentWorldFixture.DefaultPlayerSpawner],
            [new AgentSpawnerDefinition("alien_fighter", left, 0, 2, 11, 1, 1000, 0),
                new AgentSpawnerDefinition("alien_fighter", right, 0, 3, 22, 2, 2000, 0)]));
        world.StepAgentSpawners(10);
        Assert.That(world.Entities, Is.Empty, "Installing descriptions must not start gameplay spawning before activation.");
        world.Population!.ActivateAgentSpawners();
        world.Population.ActivateAgentSpawners();
        world.StepAgentSpawners(1);
        Assert.That(ShipsAt(world, left), Is.EqualTo(1));
        Assert.That(ShipsAt(world, right), Is.Zero);
        world.StepAgentSpawners(1);
        Assert.That(ShipsAt(world, left), Is.EqualTo(1));
        Assert.That(ShipsAt(world, right), Is.EqualTo(1));
        world.StepAgentSpawners(2);
        world.StepAgentSpawners(10);
        Assert.That(ShipsAt(world, left), Is.EqualTo(1));
        Assert.That(ShipsAt(world, right), Is.EqualTo(2));
        foreach (var ship in world.Entities.Values)
        {
            Assert.That(ship.Agent!.CaptureState().SquadId, Is.EqualTo(ship.GlobalPosition == left ? 11 : 22));
            Assert.That(ship.Definition.Enemy!.Weapon.Presentation.Id, Is.EqualTo("laser_standard"));
        }
        world.Clear();
        Assert.That(world.Entities, Is.Empty);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
        world.StepAgentSpawners(10);
        Assert.That(world.Entities, Is.Empty);
    }

    [Test]
    public void ClientsCannotInstallPopulationOrCreateInitialContent()
    {
        using var context = new TestWorldContext(authoritative: false);
        Assert.Throws<InvalidOperationException>(() => context.GameWorld.InstallPopulation(
            new WorldPopulationDefinition(1, [DevelopmentWorldFixture.DefaultPlayerSpawner], [])));
        Assert.That(context.GameWorld.Entities, Is.Empty);
        Assert.That(context.GameWorld.ItemStore.IsEmpty, Is.True);
    }

    [Test]
    public void InvalidLoadoutReferenceFailsBeforeInstallingPopulation()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        var invalid = new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner with { LoadoutId = "missing-loadout" }], []);
        Assert.Throws<KeyNotFoundException>(() => world.InstallPopulation(invalid));
        Assert.That(world.Population, Is.Null);
        Assert.That(world.Entities, Is.Empty);
        Assert.That(world.ItemStore.IsEmpty, Is.True);
        Assert.DoesNotThrow(() => world.InstallPopulation(new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner], [])));
        world.ApproveSpawn(1, new PlayerStartupData("fighter"));
        Assert.That(world.Players, Has.Count.EqualTo(1));
    }

    [Test]
    public void RestoredWorldKeepsInventoryAndSpawnOriginsWithoutReactivatingFixtureAgents()
    {
        using var sourceContext = new TestWorldContext();
        using var restoredContext = new TestWorldContext();
        var source = sourceContext.GameWorld;
        var restored = restoredContext.GameWorld;
        var player = new PlayerSpawnerDefinition(new Vector2(1200, 600), 2, 140, .5f, "starter");
        var population = new WorldPopulationDefinition(1, [player],
            [new AgentSpawnerDefinition("alien_fighter", Vector2.Zero, 0, 2, 1, 2, 1000, 0)]);
        source.InstallPopulation(population);
        source.ApproveSpawn(1, new PlayerStartupData("fighter"));
        var ship = source.Players[1].ControlledShip!;
        Assert.That(source.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "iron_ore", 7),
            Is.EqualTo(InventoryResult.Success));
        var state = source.CaptureState(0, 0);
        restored.RestoreState(state);
        restored.InstallPopulation(population);
        Assert.Throws<InvalidOperationException>(() => restored.Population!.ActivateAgentSpawners());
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

    private static int ShipsAt(GameWorld world, Vector2 position)
    {
        var count = 0;
        foreach (var ship in world.Entities.Values)
            if (ship.GlobalPosition == position) count++;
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
