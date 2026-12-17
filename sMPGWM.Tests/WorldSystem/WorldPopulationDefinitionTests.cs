using Godot;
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
        var agents = new[] { new AgentSpawnerDefinition("alien_fighter", new Vector2(10, 20), 0, 2, 1, 2, 1000, 20) };
        var definition = new WorldPopulationDefinition(42, players, agents);
        var originalPlayer = players[0];
        var originalAgent = agents[0];
        players[0] = players[0] with { Origin = Vector2.Zero };
        agents[0] = agents[0] with { Position = Vector2.Zero };
        Assert.That(definition.Players[0], Is.EqualTo(originalPlayer));
        Assert.That(definition.Agents[0], Is.EqualTo(originalAgent));
    }

    [Test]
    public void InvalidSpawnerRulesAreRejectedBeforePopulationInstallation()
    {
        var player = DevelopmentWorldFixture.DefaultPlayerSpawner;
        var agent = new AgentSpawnerDefinition("alien_fighter", Vector2.Zero, 0, 2, 1, 1, 1000, 10);
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player with { Columns = 0 }], []));
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player with { Spacing = 0 }], []));
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player with { Rotation = float.NaN }], []));
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player], [agent with { MaximumPopulation = -1 }]));
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player], [agent with { IntervalMs = 0 }]));
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player], [agent with { Radius = float.PositiveInfinity }]));
    }

    [Test]
    public void DevelopmentFixtureTogglesContentWithoutChangingPlayerPlacement()
    {
        var catalogues = GameplayTestData.Load();
        var empty = DevelopmentWorldFixture.Create(false, false, 42);
        var complete = DevelopmentWorldFixture.Create(true, true, 42);
        Assert.That(empty.Agents, Is.Empty);
        Assert.That(complete.Agents, Has.Count.EqualTo(1));
        Assert.That(complete.Players[0].Origin, Is.EqualTo(empty.Players[0].Origin));
        Assert.That(complete.Players[0].LoadoutId, Is.Not.EqualTo(empty.Players[0].LoadoutId));
        Assert.That(catalogues.Loadouts.GetById(complete.Players[0].LoadoutId).StartingInventoryId,
            Is.Not.EqualTo(catalogues.Loadouts.GetById(empty.Players[0].LoadoutId).StartingInventoryId));
    }
}
