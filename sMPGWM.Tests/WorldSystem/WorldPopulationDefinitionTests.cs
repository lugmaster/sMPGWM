using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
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

    [TestCase("MaxSpawned", -1)]
    [TestCase("Count", 0)]
    [TestCase("Count", 7)]
    [TestCase("IntervalMs", 0)]
    [TestCase("Radius", -1)]
    [TestCase("ShipId", "fighter")]
    [TestCase("ShipId", "unknown")]
    public void SpawningsRequireValidLimitsAndEnemyShips(string field, object value)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "spawning_definition.yml")
                document["SpawningDefinitions"]![0]!["Spawnings"]![0]![field] = JToken.FromObject(value);
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.SpawningDefinitionSource));
        Assert.That(error.Message, Does.Contain(field));
    }

    [Test]
    public void SpawningIdsMustBeUniqueWithinTheirDefinition()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "spawning_definition.yml") return;
            var entries = document["SpawningDefinitions"]![1]!["Spawnings"]!;
            entries[1]!["SpawningId"] = entries[0]!["SpawningId"];
        }));
        Assert.That(error!.Message, Does.Contain("Duplicate SpawningId").And.Contain("pirate_fighters"));
    }

    [Test]
    public void SharedLimitMustCoverEverySpawningId()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "spawning_definition.yml") document["SpawningDefinitions"]![1]!["MaxSpawned"] = 2;
        }));
        Assert.That(error!.Message, Does.Contain("pirate_t2").And.Contain("MaxSpawned"));
    }

    [TestCase(3, 3)]
    [TestCase(10, 4)]
    public void StationPopulationBudgetUsesTheReachableLiveLimit(int maximum, int expected)
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "spawning_definition.yml") document["SpawningDefinitions"]![1]!["MaxSpawned"] = maximum;
        });
        var spawning = data.SpawningDefinitions.GetById("pirate_t2");
        Assert.That(spawning.MaxSpawned, Is.EqualTo(maximum));
        Assert.That(spawning.PopulationLimit, Is.EqualTo(expected));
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
