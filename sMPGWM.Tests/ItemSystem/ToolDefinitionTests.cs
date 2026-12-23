using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ToolDefinitionTests
{
    [Test]
    public void PackagedToolsRetainTheirIndependentCapacityAndEnergyValues()
    {
        var data = GameplayTestData.Load();
        var mining = (MiningLaserItemDefinition)data.Items.GetById("mining_laser_mk1");
        var repair = (RepairingLaserItemDefinition)data.Items.GetById("repairing_laser_mk1");
        Assert.Multiple(() =>
        {
            Assert.That(((ToolFixtureItemDefinition)data.Items.GetById("basic_tool_fixture")).ToolSlots, Is.EqualTo(5));
            Assert.That(mining.Mass, Is.EqualTo(8));
            Assert.That(repair.Mass, Is.EqualTo(10));
            Assert.That(mining.Targets, Is.EqualTo(TargetCategories.Neutral));
            Assert.That(repair.Targets, Is.EqualTo(TargetCategories.Allied | TargetCategories.Neutral | TargetCategories.Enemy));
            Assert.That(mining.Impact, Is.EqualTo(6));
            Assert.That(mining.EfficiencyPercent, Is.EqualTo(65));
            Assert.That(repair.Repaired * repair.PulseInterval, Is.EqualTo(3));
            Assert.That(mining.EnergyConsumption, Is.EqualTo(2));
            Assert.That(mining.EnergyPerSec, Is.EqualTo(2));
            Assert.That(((ToolFixtureItemDefinition)data.Items.GetById("advanced_tool_fixture")).ToolSlots, Is.EqualTo(9));
            foreach (var ship in data.Ships.All)
                Assert.That(ship.Presentation.ToolFixturePoint, Is.EqualTo(new Godot.Vector2(15, 0)));
        });
    }

    [Test]
    public void InventoryTabsFollowAuthoredGroups()
    {
        var data = GameplayTestData.Load();
        foreach (var category in data.ItemCategories.All)
        {
            if (category.Id == "turret") Assert.That(category.TabCategoryId, Is.Null);
            else Assert.That(data.ItemTabs.TryGetById(category.TabCategoryId!, out _), Is.True, category.Id);
        }
        Assert.That(data.ItemTabs.TryGetById("defense", out _), Is.False);
        foreach (var id in new[] { "light_hull", "medium_hull", "heavy_hull", "shield_generator" })
            Assert.That(data.ItemCategories.GetById(id).TabCategoryId, Is.EqualTo("modules"), id);
        Assert.That(data.ItemCategories.GetById("resource").TabCategoryId, Is.EqualTo("crafting"));
        Assert.That(data.ItemCategories.GetById("drone").TabCategoryId, Is.EqualTo("consumable"));
        Assert.That(data.ItemCategories.GetById("kit").TabCategoryId, Is.EqualTo("consumable"));
        Assert.That(data.ItemCategories.GetById("psionic_runtime").TabCategoryId, Is.EqualTo("runtimes"));
    }

    [Test]
    public void UnknownTabReferenceNamesTheCategorySource()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "item_category_definitions.yml") document["Categories"]![0]!["TabCategoryId"] = "missing";
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(ItemCatalogueLoader.CategorySource));
        Assert.That(error.Message, Does.Contain("TabCategoryId").And.Contain("missing"));
    }

    [TestCase("drone", "modules")]
    [TestCase("kit", "modules")]
    [TestCase("psionic_runtime", "modules")]
    public void RuntimeAndConsumableTabsRequireTheCorrectCategory(string id, string tab)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "item_category_definitions.yml")
                GameplayTestData.Find((JArray)document["Categories"]!, id)["TabCategoryId"] = tab;
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(ItemCatalogueLoader.CategorySource));
        Assert.That(error.Message, Does.Contain("TabCategoryId").And.Contain(id));
    }

    [TestCase("drone", "psionic_drain")]
    [TestCase("drone", "disruptiveExplosion")]
    [TestCase("kit", "disruptiveExplosion")]
    [TestCase("drone", "cloak")]
    [TestCase("kit", "salvageDrones")]
    public void ConsumableRejectsIncompatibleTargets(string category, string skill)
    {
        var id = category == "kit" ? "health_kit" : "repair_drone";
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != category + ".yml") return;
            var item = GameplayTestData.Find((JArray)document["Items"]!, id);
            item["Abilities"]![0]!["AbilityId"] = skill;
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(category + ".yml"));
        Assert.That(error.Message, Does.Contain(id).And.Contain(category).And.Contain(skill));
    }

    [TestCase("drone", "launchShockwave", "mechanical")]
    [TestCase("kit", "raiseHealth", "ship")]
    public void ConsumableLeavesSharedTargetingProfileIntact(string category, string skill, string targetingId)
    {
        var id = category == "kit" ? "health_kit" : "repair_drone";
        var data = GameplayTestData.LoadWithProjectileAbility(edit: (file, document) =>
        {
            if (file != category + ".yml") return;
            var item = GameplayTestData.Find((JArray)document["Items"]!, id);
            if (category == "drone") item["Targets"] = new JArray("Enemy");
            if (skill == "launchShockwave") item["AffectedTargets"] = new JArray("Enemy");
            item["Abilities"]![0]!["AbilityId"] = skill;
        });
        var consumable = (ConsumableItemDefinition)data.Items.GetById(id);
        Assert.That(consumable.CategoryId, Is.EqualTo(category));
        Assert.That(consumable.Targets, Is.EqualTo(category == "kit" ? TargetCategories.Self : TargetCategories.Enemy));
        if (skill == "launchShockwave")
        {
            Assert.That(consumable.AffectedTargets, Is.EqualTo(TargetCategories.Enemy));
            Assert.That(data.AbilityDefinitions.GetById(skill).AffectedTargets, Is.EqualTo(TargetCategories.Enemy));
        }
        Assert.That(data.AbilityDefinitions.GetById(skill).TargetingId, Is.EqualTo(targetingId));
    }

    [TestCase("launchShockwave", false)]
    [TestCase("raiseHealth", true)]
    public void DroneAreaTargetsMustMatchTheAbilityEffect(string skill, bool addAreaTargets)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.LoadWithProjectileAbility(edit: (file, document) =>
        {
            if (file != "drone.yml") return;
            var item = GameplayTestData.Find((JArray)document["Items"]!, "repair_drone");
            item["Targets"] = new JArray("Enemy");
            item["Abilities"]![0]!["AbilityId"] = skill;
            if (addAreaTargets) item["AffectedTargets"] = new JArray();
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("drone.yml"));
        Assert.That(error.Message, Does.Contain("repair_drone").And.Contain("AffectedTargets"));
    }

    [TestCase("ToolSlots", "2.5")]
    [TestCase("PulseInterval", "0.001")]
    [TestCase("EfficiencyPercent", "101")]
    [TestCase("Targets", "['Enemy']")]
    public void InvalidMiningConfigurationIsRejected(string field, string value)
    {
        var document = GameplayTestData.Read("items/mining_laser.yml", "items/mining_laser.schema.yml");
        document["Items"]![0]![field] = JToken.Parse(value);
        var categories = ItemCatalogueLoader.LoadCategories(Read, _ => null!, ItemCatalogueLoader.LoadDropPresentations(Read));
        var weapons = GameplayTestData.LoadWeapons();
        Assert.Throws<ArgumentException>(() => ItemDefinitionParser.ParseItem(document["Items"]![0]!, categories.GetById, _ => null!, weapons));
    }

    [Test]
    public void EquippedToolsContributeIdleDemandButNotFiringDemandToEquipmentStats()
    {
        var data = GameplayTestData.Load();
        var slots = EquipmentSlotDefinition.Defaults;
        var entities = new ItemEntity?[slots.Count];
        var mining = data.Items.GetById("mining_laser_mk2");
        for (var index = 0; index < slots.Count; index++)
            if (slots[index].AcceptedCategory == "mining_lasers")
            {
                var item = new ItemEntity(default, mining, 1);
                Assert.That(((ToolItemDefinition)item.ItemDefinition).Presentation, Is.SameAs(data.ToolPresentations.GetById("shader")));
                Assert.That(item.WeaponExecutionPlan, Is.Null);
                Assert.That(item.ToolRuntimeState, Is.Not.Null);
                entities[index] = item;
                break;
            }
        var ship = data.Ships.GetById("fighter");
        var stats = EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, entities, slots);
        Assert.That(stats.EnergyConsumption, Is.EqualTo(22));
        Assert.That(stats.Mass, Is.EqualTo(ship.Mass + mining.Mass));
    }

    [Test]
    public void ToolCapacityConstrainsCombinedMassAndHeldEnergyBounds()
    {
        var data = GameplayTestData.Load();
        var items = new ItemDefinition[data.Items.All.Count];
        for (var index = 0; index < items.Length; index++)
            items[index] = data.Items.All[index] is ToolItemDefinition tool
                ? tool with { Mass = (double)float.MaxValue / 3 }
                : data.Items.All[index];
        Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(data.Ships.All, items));
        for (var index = 0; index < items.Length; index++)
            if (items[index] is ToolFixtureItemDefinition fixture) items[index] = fixture with { ToolSlots = 1 };
        Assert.DoesNotThrow(() => EquipmentDefinitionValidator.Validate(data.Ships.All, items));

        for (var index = 0; index < items.Length; index++)
            items[index] = data.Items.All[index] is ToolItemDefinition tool
                ? tool with { EnergyPerSec = double.MaxValue }
                : data.Items.All[index];
        var error = Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(data.Ships.All, items));
        Assert.That(error!.Message, Does.Contain("combined energy demand"));
    }

    private static JObject Read(CatalogueSource source) =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
}
