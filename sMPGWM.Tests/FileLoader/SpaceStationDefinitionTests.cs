using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.FileLoader;

public class SpaceStationDefinitionTests
{
    private static JObject Row() => (JObject)GameplayTestData.Read("space_station_definitions.yml",
        "space_station_schema.yml")["SpaceStations"]![0]!;

    [TestCase("trading_station")]
    [TestCase("manufacturing_station")]
    [TestCase("refinery_station")]
    [TestCase("armory_station")]
    public void PackagedStationPreservesFlatStatsAndDesignerHubs(string id)
    {
        var station = GameplayTestData.Load().SpaceStations.GetById(id);
        Assert.That(station.Id, Is.EqualTo(id));
        Assert.That(station.HubPoints, Has.Count.EqualTo(4));
        Assert.That(station.Health, Is.EqualTo(1500));
        Assert.That(station.HealthRegeneration, Is.EqualTo(50));
        Assert.That(station.ShieldCapacity, Is.EqualTo(1000));
        Assert.That(station.RechargeTime, Is.EqualTo(5000));
        Assert.That(station.DownTime, Is.EqualTo(8000));
    }

    [Test]
    public void HubsMayBeAbsentOrHaveArbitraryCount()
    {
        var row = Row();
        row.Remove("HubPoints");
        Assert.That(SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true).HubPoints, Is.Empty);
        row["HubPoints"] = new JArray { new JArray(-12, 14) };
        Assert.That(SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true).HubPoints, Has.Count.EqualTo(1));
    }

    [TestCase("Health", 0)]
    [TestCase("RechargeTime", 0)]
    [TestCase("DownTime", -1)]
    [TestCase("HealthRegeneration", -1)]
    public void InvalidStatsAreRejected(string field, double value)
    {
        var row = Row();
        row[field] = value;
        Assert.Throws<ArgumentException>(() => SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true));
    }

    [Test]
    public void MissingTextureIsRejected()
    {
        Assert.Throws<ArgumentException>(() => SpaceStationDefinitionParser.Parse(Row(), _ => new IconDefinition(), _ => false));
    }

    [TestCase("refinery_station", "material", 22)]
    [TestCase("manufacturing_station", "product", 5)]
    [TestCase("armory_station", "light_weapon", 2)]
    public void BundledStationRecipesMatchItsCategory(string stationId, string categoryId, int count)
    {
        var data = GameplayTestData.Load();
        var station = data.SpaceStations.GetById(stationId);
        var recipeIds = new HashSet<string>(station.CraftingRecipeIds, StringComparer.Ordinal);
        Assert.That(station.CraftingRecipeIds, Has.Count.EqualTo(count));
        Assert.That(recipeIds, Has.Count.EqualTo(count));
        foreach (var id in recipeIds)
            Assert.That(data.CraftingRecipes.GetById(id).CategoryId, Is.EqualTo(categoryId), id);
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
        Assert.Throws<ArgumentException>(() => SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true));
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

    [Test]
    public void StationCanReferenceAModAddedRecipe()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "crafting_recipe_definitions.yml")
            {
                var recipes = (JArray)document["CraftingRecipeDefinitions"]!;
                var recipe = (JObject)recipes[0]!.DeepClone();
                recipe["Id"] = "mod_recipe";
                recipes.Add(recipe);
            }
            if (file == "space_station_definitions.yml")
                GameplayTestData.Find((JArray)document["SpaceStations"]!, "trading_station")["CraftingRecipeIds"] =
                    new JArray("mod_recipe");
        });
        Assert.That(data.SpaceStations.GetById("trading_station").CraftingRecipeIds, Is.EqualTo(new[] { "mod_recipe" }));
    }

    [TestCase("missing")]
    [TestCase("not_array")]
    [TestCase("duplicate")]
    [TestCase("blank")]
    [TestCase("not_string")]
    public void InvalidRecipeListsAreRejected(string mutation)
    {
        var row = Row();
        switch (mutation)
        {
            case "missing": row.Remove("CraftingRecipeIds"); break;
            case "not_array": row["CraftingRecipeIds"] = "hydrogen_recipe"; break;
            case "duplicate": row["CraftingRecipeIds"] = new JArray("hydrogen_recipe", "hydrogen_recipe"); break;
            case "blank": row["CraftingRecipeIds"] = new JArray(" "); break;
            case "not_string": row["CraftingRecipeIds"] = new JArray(1); break;
        }
        Assert.Throws<ArgumentException>(() => SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true));
    }
}
