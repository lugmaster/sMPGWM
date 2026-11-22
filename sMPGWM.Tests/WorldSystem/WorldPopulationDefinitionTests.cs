using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

public sealed class WorldPopulationDefinitionTests
{
    [Test]
    public void PlayerSpawnerUsesItsOwnOriginAndGridForLaterJoins()
    {
        var spawner = new PlayerSpawnerDefinition(new Vector2(-300, 700), 2, 180, .5f, "starter");
        Assert.That(spawner.Position(0), Is.EqualTo(new Vector2(-300, 700)));
        Assert.That(spawner.Position(1), Is.EqualTo(new Vector2(-120, 700)));
        Assert.That(spawner.Position(2), Is.EqualTo(new Vector2(-300, 880)));
        Assert.That(spawner.Position(9), Is.EqualTo(new Vector2(-120, 1420)));
        Assert.Throws<ArgumentOutOfRangeException>(() => spawner.Position(-1));
    }

    [Test]
    public void PopulationOwnsItsSpawnerArrays()
    {
        var players = new[] { DevelopmentWorldFixture.DefaultPlayerSpawner };
        var agents = new[] { new AgentSpawnerDefinition("alien_fighter", new Vector2(10, 20), 0, 2, 1, "alien_fighter", 2, 1000, 20) };
        var asteroids = new[] { new AsteroidSpawnerDefinition(1, "development_resources", new Vector2(3000, 0)) };
        var definition = new WorldPopulationDefinition(42, players, agents, asteroids);
        var originalPlayer = players[0];
        var originalAgent = agents[0];
        var originalAsteroid = asteroids[0];
        players[0] = players[0] with { Origin = Vector2.Zero };
        agents[0] = agents[0] with { Position = Vector2.Zero };
        asteroids[0] = asteroids[0] with { Position = Vector2.Zero };
        Assert.That(definition.Players[0], Is.EqualTo(originalPlayer));
        Assert.That(definition.Agents[0], Is.EqualTo(originalAgent));
        Assert.That(definition.Asteroids[0], Is.EqualTo(originalAsteroid));
    }

    [TestCase(0, 140, 0)]
    [TestCase(4, 0, 0)]
    [TestCase(4, float.PositiveInfinity, 0)]
    [TestCase(4, 140, float.NaN)]
    public void InvalidPlayerPlacementIsRejectedBeforePopulationInstallation(int columns, float spacing, float rotation)
    {
        var spawner = DevelopmentWorldFixture.DefaultPlayerSpawner with
        { Columns = columns, Spacing = spacing, Rotation = rotation };
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [spawner], [], []));
    }

    [TestCase(-1, 1000, 10)]
    [TestCase(1, 0, 10)]
    [TestCase(1, double.NaN, 10)]
    [TestCase(1, 1000, -1)]
    [TestCase(1, 1000, float.PositiveInfinity)]
    public void InvalidAgentRulesAreRejectedBeforePopulationInstallation(int maximum, double interval, float radius)
    {
        var spawner = new AgentSpawnerDefinition("alien_fighter", Vector2.Zero, 0, 2, 1,
            "alien_fighter", maximum, interval, radius);
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner], [spawner], []));
    }

    [Test]
    public void DuplicateAsteroidFieldIdentityIsRejectedBeforeGeneration()
    {
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1,
            [DevelopmentWorldFixture.DefaultPlayerSpawner], [],
            [new AsteroidSpawnerDefinition(7, "development_resources", Vector2.Zero),
                new AsteroidSpawnerDefinition(7, "development_resources_green_b", new Vector2(3000, 0))]));
    }

    [Test]
    public async Task SharedPopulationResolvesPresetIdsAndReproducesSeededFields()
    {
        var catalogue = Catalogue();
        var position = new Vector2(3000, -2000);
        var definition = new WorldPopulationDefinition(42, [DevelopmentWorldFixture.DefaultPlayerSpawner], [],
            [new AsteroidSpawnerDefinition(7, "development_resources_green_b", position)]);
        var first = await WorldPopulation.GenerateAsteroidsAsync(definition, catalogue, 31, () => Task.CompletedTask);
        var second = await WorldPopulation.GenerateAsteroidsAsync(definition, catalogue, 31, () => Task.CompletedTask);
        Assert.That(first.Seed, Is.EqualTo(42));
        Assert.That(first.Fields, Has.Count.EqualTo(1));
        Assert.That(first.Fields[0].FieldId, Is.EqualTo(7));
        Assert.That(first.Fields[0].Center, Is.EqualTo(position));
        Assert.That(catalogue.Fields[first.Fields[0].PresetIndex].Id, Is.EqualTo("development_resources_green_b"));
        Assert.That(first.Instances[0].InstanceId, Is.EqualTo(31));
        Assert.That(first.Instances, Is.EqualTo(second.Instances));
        Assert.That(first.NextInstanceId, Is.EqualTo(31 + first.Instances.Count));
    }

    [Test]
    public void SharedPopulationRejectsUnknownAsteroidPreset()
    {
        var definition = new WorldPopulationDefinition(42, [DevelopmentWorldFixture.DefaultPlayerSpawner], [],
            [new AsteroidSpawnerDefinition(1, "missing", Vector2.Zero)]);
        Assert.ThrowsAsync<ArgumentException>(async () =>
            await WorldPopulation.GenerateAsteroidsAsync(definition, Catalogue(), 1, () => Task.CompletedTask));
    }

    [Test]
    public void DevelopmentFixtureTogglesContentWithoutChangingPlayerPlacement()
    {
        var catalogue = Catalogue();
        var catalogues = GameplayTestData.Load();
        var ships = catalogues.Ships.All;
        var empty = DevelopmentWorldFixture.Create(false, false, false, catalogue, ships, 42);
        var complete = DevelopmentWorldFixture.Create(true, true, true, catalogue, ships, 42);
        Assert.That(empty.Agents, Is.Empty);
        Assert.That(empty.Asteroids, Is.Empty);
        Assert.That(complete.Agents, Has.Count.EqualTo(1));
        Assert.That(complete.Asteroids, Has.Count.EqualTo(2));
        Assert.That(complete.Players[0].Origin, Is.EqualTo(empty.Players[0].Origin));
        Assert.That(complete.Players[0].LoadoutId, Is.Not.EqualTo(empty.Players[0].LoadoutId));
        Assert.That(catalogues.Loadouts.GetById(complete.Players[0].LoadoutId).StartingInventoryId,
            Is.Not.EqualTo(catalogues.Loadouts.GetById(empty.Players[0].LoadoutId).StartingInventoryId));
    }

    private static AsteroidCatalogue Catalogue() => AsteroidCatalogueLoader.Load(source => GameplayTestData.Read(
        source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName), _ => new Vector2I(4096, 4096));
}
