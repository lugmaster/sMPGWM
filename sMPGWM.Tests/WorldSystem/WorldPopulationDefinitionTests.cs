using Godot;
using Newtonsoft.Json.Linq;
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
        var definition = new WorldPopulationDefinition(42, players);
        var originalPlayer = players[0];
        players[0] = players[0] with { Origin = Vector2.Zero };
        Assert.That(definition.Players[0], Is.EqualTo(originalPlayer));
    }

    [Test]
    public void InvalidSpawnerRulesAreRejectedBeforePopulationInstallation()
    {
        var player = DevelopmentWorldFixture.DefaultPlayerSpawner;
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player with { Columns = 0 }]));
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player with { Spacing = 0 }]));
        Assert.Throws<ArgumentException>(() => new WorldPopulationDefinition(1, [player with { Rotation = float.NaN }]));
    }

    [TestCase("MaximumPopulation", -1)]
    [TestCase("IntervalMs", 0)]
    [TestCase("Radius", -1)]
    [TestCase("ShipId", "fighter")]
    [TestCase("ShipId", "unknown")]
    public void AgentSpawnersRequireValidLimitsAndEnemyShips(string field, object value)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "agent_spawners.yml")
                document["AgentSpawners"]![0]![field] = JToken.FromObject(value);
        }));
        Assert.That(error!.Message, Does.Contain("agent_spawners.yml"));
    }

    [Test]
    public void DevelopmentFixtureTogglesContentWithoutChangingPlayerPlacement()
    {
        var catalogues = GameplayTestData.Load();
        var empty = DevelopmentWorldFixture.Create(false, false, 42);
        var complete = DevelopmentWorldFixture.Create(true, true, 42);
        Assert.That(empty.SpawnStationId, Is.Null);
        Assert.That(complete.SpawnStationId, Is.EqualTo("pirate_station_t1"));
        Assert.That(complete.Players[0].Origin, Is.EqualTo(empty.Players[0].Origin));
        Assert.That(complete.Players[0].LoadoutId, Is.Not.EqualTo(empty.Players[0].LoadoutId));
        Assert.That(catalogues.Loadouts.GetById(complete.Players[0].LoadoutId).StartingInventoryId,
            Is.Not.EqualTo(catalogues.Loadouts.GetById(empty.Players[0].LoadoutId).StartingInventoryId));
    }
}
