using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.FileLoader;

public class SpaceStationDefinitionTests
{
    private static JObject Row() => (JObject)GameplayTestData.Read("space_station_definitions.yml",
        "space_station_schema.yml")["SpaceStations"]![0]!;

    private static JObject PresentationRow() => (JObject)GameplayTestData.Read("space_station_presentations.yml",
        "space_station_presentations.schema.yml")["SpaceStationPresentations"]![0]!;

    private static SpaceStationDefinition Parse(JObject row)
    {
        var data = GameplayTestData.Load();
        return SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), data.SpaceStationPresentations,
            data.Items, data.SpawningDefinitions);
    }

    [Test]
    public void PirateStationT1LaunchesOnlyFightersWithoutTurretsOrDockingHubs()
    {
        var data = GameplayTestData.Load();
        var pirate = data.SpaceStations.GetById("pirate_station_t1");
        Assert.That(pirate.HasHubs, Is.False);
        Assert.That(pirate.Turrets, Is.Empty);
        var spawning = data.SpawningDefinitions.GetById("pirate_t1");
        Assert.That(pirate.SpawningDefinition, Is.SameAs(spawning));
        Assert.That(spawning.MaxSpawned, Is.EqualTo(2));
        Assert.That(spawning.Spawnings, Has.Count.EqualTo(1));
        var fighters = spawning.Spawnings[0];
        Assert.That(fighters.Ship, Is.SameAs(data.Ships.GetById("alien_fighter")));
        Assert.That(fighters.Count, Is.EqualTo(1));
        Assert.That(fighters.IntervalMs, Is.EqualTo(12000));
        Assert.That(fighters.MaxSpawned, Is.EqualTo(2));
    }

    [Test]
    public void PirateStationT2ArmsFourOrderedMountsAndLaunchesThreeShipClassesWithoutDockingHubs()
    {
        var data = GameplayTestData.Load();
        var pirate = data.SpaceStations.GetById("pirate_station_t2");
        Assert.That(pirate.HasHubs, Is.False);
        Assert.That(pirate.FactionId, Is.EqualTo(2));
        var spawning = data.SpawningDefinitions.GetById("pirate_t2");
        Assert.That(pirate.SpawningDefinition, Is.SameAs(spawning));
        Assert.That(spawning.MaxSpawned, Is.EqualTo(4));
        Assert.That(spawning.Spawnings, Has.Count.EqualTo(3));
        Assert.That(spawning.Spawnings[0].Ship.Enemy!.Tier, Is.EqualTo(1));
        Assert.That(spawning.Spawnings[1].Ship.Enemy!.Tier, Is.EqualTo(2));
        Assert.That(spawning.Spawnings[2].Ship.Enemy!.Tier, Is.EqualTo(3));
        Assert.That(pirate.Presentation.TexturePath, Is.EqualTo("res://assets/mocks/building_spacestation_pirate.png"));
        Assert.That(pirate.Turrets, Has.Count.EqualTo(4));
        Assert.That(pirate.Presentation.TurretPoints, Has.Count.EqualTo(4));
        var pixels = new Godot.Vector2[] { new(112, 110), new(143, 110), new(112, 145), new(143, 145) };
        for (var i = 0; i < pixels.Length; i++)
        {
            Assert.That(pirate.Turrets[i], Is.SameAs(data.Items.GetById("laser_turret_mk1")));
            Assert.That(pirate.Presentation.TurretPoints[i], Is.EqualTo(pixels[i] - new Godot.Vector2(127.5f, 127.5f)));
        }
    }

    [Test]
    public void StationsCanOmitHubsTurretsAndSpawnersIndependently()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "space_station_definitions.yml") return;
            var pirate = GameplayTestData.Find((JArray)document["SpaceStations"]!, "pirate_station_t2");
            pirate.Remove("SpawningDefinitionId");
            pirate.Remove("TurretIds");
        });
        var station = data.SpaceStations.GetById("pirate_station_t2");
        Assert.That(station.HasHubs, Is.False);
        Assert.That(station.SpawningDefinition, Is.Null);
        foreach (var service in data.SpaceStations.All)
            if (service.FactionId == 0) Assert.That(service.SpawningDefinition, Is.Null);
        Assert.That(station.Turrets, Is.Empty);
        Assert.That(data.SpaceStations.GetById("trading_station").Presentation.TurretPoints, Is.Empty);
    }

    [Test]
    public void StationsCanShareASpawningDefinition()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "space_station_definitions.yml")
                GameplayTestData.Find((JArray)document["SpaceStations"]!, "pirate_station_t2")["SpawningDefinitionId"] = "pirate_t1";
        });
        Assert.That(data.SpaceStations.GetById("pirate_station_t2").SpawningDefinition,
            Is.SameAs(data.SpaceStations.GetById("pirate_station_t1").SpawningDefinition));
    }

    [TestCase("SpawningDefinitionId", "'missing_definition'")]
    [TestCase("SpawningDefinitionId", "['pirate_t1']")]
    [TestCase("TurretIds", "['laser_turret_mk1']")]
    [TestCase("TurretIds", "['laser_mk1', 'laser_mk1', 'laser_mk1', 'laser_mk1']")]
    public void InvalidStationLoadoutReferencesReportTheStationSource(string field, string values)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "space_station_definitions.yml")
                GameplayTestData.Find((JArray)document["SpaceStations"]!, "pirate_station_t2")[field] = JToken.Parse(values);
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.SpaceStationSource));
        Assert.That(error.Message, Does.Contain(field));
    }

    [Test]
    public void StationCanSelectItsOwnPresentationAndPreservesOrderedDockingPoints()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "space_station_presentations.yml")
            {
                var presentations = (JArray)document["SpaceStationPresentations"]!;
                var custom = (JObject)presentations[0]!.DeepClone();
                custom["Id"] = "two_hubs";
                custom["HubPoints"] = JArray.Parse("[[40, 20], [-40, 20]]");
                presentations.Add(custom);
            }
            if (file == "space_station_definitions.yml")
                GameplayTestData.Find((JArray)document["SpaceStations"]!, "armory_station")["PresentationId"] = "two_hubs";
        });
        var armory = data.SpaceStations.GetById("armory_station");
        Assert.That(armory.Presentation, Is.SameAs(data.SpaceStationPresentations.GetById("two_hubs")));
        Assert.That(armory.Presentation.HubPoints, Is.EqualTo(new[] { new Godot.Vector2(40, 20), new Godot.Vector2(-40, 20) }));
        Assert.That(data.SpaceStations.GetById("trading_station").Presentation.HubPoints, Has.Count.EqualTo(4));
    }

    [Test]
    public void HubsMayBeAbsentOrHaveArbitraryCount()
    {
        var row = PresentationRow();
        row.Remove("HubPoints");
        Assert.That(SpaceStationPresentationDefinition.Parse(row, _ => true, GameplayTestData.LoadExplosions()).HubPoints, Is.Empty);
        row["HubPoints"] = new JArray { new JArray(-12, 14) };
        Assert.That(SpaceStationPresentationDefinition.Parse(row, _ => true, GameplayTestData.LoadExplosions()).HubPoints, Has.Count.EqualTo(1));
    }

    [Test]
    public void BundledStationsSetNetEnergyAndFlatShieldRates()
    {
        foreach (var station in GameplayTestData.Load().SpaceStations.All)
        {
            var pirate = station.FactionId == 2;
            Assert.That(station.EnergyRegenerationPerSecond, Is.EqualTo(pirate ? 60 : 200));
            Assert.That(station.EnergyStorage, Is.EqualTo(pirate ? 100 : 1000));
            Assert.That(station.ShieldRegenerationPerSecond, Is.EqualTo(pirate ? 10 : 200));
            Assert.That(station.ShieldRecoveryPerSecond, Is.EqualTo(2 * station.ShieldRegenerationPerSecond));
            Assert.That(station.EnergyPerShieldPoint, Is.EqualTo(1));
        }
    }

    [Test]
    public void StationsCanSetIndependentShieldRatesAndFreeNormalRegeneration()
    {
        var row = Row();
        row["ShieldRegenerationPerSecond"] = 2.5;
        row["ShieldRecoveryPerSecond"] = 7;
        row["EnergyPerShieldPoint"] = 0;
        var station = Parse(row);
        Assert.That(station.ShieldRegenerationPerSecond, Is.EqualTo(2.5));
        Assert.That(station.ShieldRecoveryPerSecond, Is.EqualTo(7));
        Assert.That(station.EnergyPerShieldPoint, Is.Zero);
    }

    [Test]
    public void UnshieldedStationsRequireZeroShieldSettings()
    {
        var row = Row();
        string[] fields = ["ShieldRegenerationPerSecond", "ShieldRecoveryPerSecond", "EnergyPerShieldPoint", "DownTime"];
        row["ShieldCapacity"] = 0;
        foreach (var field in fields) row[field] = 0;
        Assert.That(Parse(row).ShieldCapacity, Is.Zero);
        foreach (var field in fields)
        {
            row[field] = 1;
            Assert.Throws<ArgumentException>(() => Parse(row), field);
            row[field] = 0;
        }
    }

    [TestCase("ShieldRegenerationPerSecond", 0)]
    [TestCase("ShieldRecoveryPerSecond", 0)]
    [TestCase("EnergyPerShieldPoint", -1)]
    [TestCase("EnergyPerShieldPoint", double.MaxValue)]
    [TestCase("DownTime", double.MaxValue)]
    [TestCase("HealthRegeneration", -1)]
    [TestCase("EnergyRegenerationPerSecond", -1)]
    [TestCase("EnergyStorage", double.PositiveInfinity)]
    [TestCase("FactionId", -1)]
    [TestCase("ToleratedHits", 1.5)]
    [TestCase("HitResetTime", 0)]
    [TestCase("LandingFine", 0)]
    public void InvalidStatsAreRejected(string field, double value)
    {
        var row = Row();
        row[field] = value;
        Assert.Throws<ArgumentException>(() => Parse(row));
    }

    [Test]
    public void StationsCanOverrideFactionAndAttackResponse()
    {
        var row = Row();
        row["FactionId"] = 1;
        row["ToleratedHits"] = 0;
        row["HitResetTime"] = 1234;
        row["LandingFine"] = 357;
        var station = Parse(row);
        Assert.That(station.FactionId, Is.EqualTo(1));
        Assert.That(station.ToleratedHits, Is.Zero);
        Assert.That(station.HitResetTime, Is.EqualTo(1234));
        Assert.That(station.LandingFine, Is.EqualTo(357));
    }

    [Test]
    public void HubCoordinatesMustBeFiniteAndFitGodotVectors()
    {
        var row = PresentationRow();
        var explosions = GameplayTestData.LoadExplosions();
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.MaxValue, -double.MaxValue })
        {
            row["HubPoints"]![0]![0] = value;
            var error = Assert.Throws<ArgumentException>(() => SpaceStationPresentationDefinition.Parse(row, _ => true, explosions));
            Assert.That(error!.Message, Does.Contain("HubPoints"));
        }
    }

    [Test]
    public void MissingTextureIsRejected()
    {
        Assert.Throws<ArgumentException>(() => SpaceStationPresentationDefinition.Parse(PresentationRow(), _ => false, GameplayTestData.LoadExplosions()));
    }

    [TestCase("refinery_station", 24, "material")]
    [TestCase("manufacturing_station", 24, "product", "light_hull", "medium_hull", "heavy_hull")]
    [TestCase("armory_station", 2, "light_weapon")]
    public void BundledStationRecipesMatchTheirCategories(string stationId, int count, params string[] categories)
    {
        var data = GameplayTestData.Load();
        var station = data.SpaceStations.GetById(stationId);
        var recipeIds = new HashSet<string>(station.CraftingRecipeIds, StringComparer.Ordinal);
        Assert.That(station.CraftingRecipeIds, Has.Count.EqualTo(count));
        Assert.That(recipeIds, Has.Count.EqualTo(station.CraftingRecipeIds.Count));
        var actual = new HashSet<string>();
        foreach (var id in recipeIds)
            actual.Add(data.CraftingRecipes.GetById(id).CategoryId);
        Assert.That(actual, Is.EquivalentTo(categories));
        Assert.That(data.SpaceStations.GetById("trading_station").CraftingRecipeIds, Is.Empty);
    }

    [Test]
    public void UpgradeServicesResolveEquipmentCategoriesIndependentlyOfRecipes()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "space_station_definitions.yml") return;
            var station = GameplayTestData.Find((JArray)document["SpaceStations"]!, "manufacturing_station");
            station["CraftingRecipeIds"] = new JArray();
            station["UpgradeEquipmentCategoryIds"] = new JArray("engine", "weapon");
        });
        var armory = data.SpaceStations.GetById("armory_station");
        var manufacturing = data.SpaceStations.GetById("manufacturing_station");
        var weapon = data.Items.GetById("laser_mk2");
        var engine = data.Items.GetById("impuls_thruster");
        Assert.That(armory.UpgradeEquipmentCategoryIds, Is.EqualTo(new[] { "weapon" }));
        Assert.That(armory.AllowsUpgrade(weapon), Is.True);
        Assert.That(armory.AllowsUpgrade(engine), Is.False);
        Assert.That(manufacturing.AllowsUpgrade(weapon), Is.True);
        Assert.That(manufacturing.AllowsUpgrade(engine), Is.True);
        Assert.That(manufacturing.AllowsUpgrade(data.Items.GetById("pale_cyan_shard")), Is.False);
        Assert.That(data.SpaceStations.GetById("refinery_station").AllowsUpgrade(weapon), Is.False);
    }

    [Test]
    public void UnknownUpgradeCategoryReportsStationAndSource()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "space_station_definitions.yml") return;
            GameplayTestData.Find((JArray)document["SpaceStations"]!, "armory_station")["UpgradeEquipmentCategoryIds"] =
                new JArray("missing_category");
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.SpaceStationSource));
        Assert.That(error.Message, Does.Contain("armory_station").And.Contain("missing_category"));
    }

    [Test]
    public void UpgradeCategoryListRejectsDuplicates()
    {
        var row = Row();
        row["UpgradeEquipmentCategoryIds"] = new JArray("weapon", "weapon");
        Assert.Throws<ArgumentException>(() => Parse(row));
    }

    [Test]
    public void MissingRecipeReferenceReportsStationAndSource()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "space_station_definitions.yml") return;
            GameplayTestData.Find((JArray)document["SpaceStations"]!, "armory_station")["CraftingRecipeIds"] =
                new JArray("missing_recipe");
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.SpaceStationSource));
        Assert.That(error.Message, Does.Contain("armory_station").And.Contain("missing_recipe"));
    }
}
