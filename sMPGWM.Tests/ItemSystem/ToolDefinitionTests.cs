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
            Assert.That(mining.EnergyConsumption, Is.EqualTo(5));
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
            var expected = category.Id switch
            {
                "engine" or "reactor" or "battery" or "radar_scanner" or "hightech_slot" or "tool_fixture" => "modules",
                "psionic_runtime" => "modules",
                "drone" or "kit" => "consumable",
                "hull" or "shield_generator" => "defense",
                "light_weapon" or "medium_weapon" or "heavy_weapon" => "weapons",
                "mining_lasers" or "repairing_lasers" => "tools",
                "resource" or "material" or "product" or "shard" or "stardust" => "crafting",
                _ => category.Id
            };
            Assert.That(category.TabCategoryId, Is.EqualTo(expected));
            Assert.That(data.ItemTabs.TryGetById(expected, out _), Is.True);
        }
        Assert.That(data.ItemTabs.TryGetById("mounting_fixtures", out _), Is.False);
        foreach (var removedTab in new[] { "engine", "reactor", "battery", "radar_scanner", "hull", "shield_generator", "hightech_slot", "tool_fixture" })
            Assert.That(data.ItemTabs.TryGetById(removedTab, out _), Is.False);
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
    [TestCase("kit", "tools")]
    [TestCase("psionic_runtime", "tools")]
    [TestCase("hightech_slot", "consumable")]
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
    [TestCase("kit", "psionic_drain")]
    [TestCase("drone", "shortRangeTeleport")]
    [TestCase("kit", "shortRangeTeleport")]
    [TestCase("drone", "cloak")]
    [TestCase("kit", "cloak")]
    [TestCase("drone", "shieldBlock")]
    [TestCase("kit", "salvageDrones")]
    [TestCase("kit", "disruptiveExplosion")]
    public void ConsumableRejectsIncompatibleTargets(string category, string skill)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "consumable.yml") return;
            var item = GameplayTestData.Find((JArray)document["Items"]!, "repair_drone");
            item["CategoryId"] = category;
            if (category == "kit") item.Remove("Targets");
            item["Abilities"]![0]!["AbilityId"] = skill;
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("consumable.yml"));
        Assert.That(error.Message, Does.Contain("repair_drone").And.Contain(category).And.Contain(skill));
    }

    [TestCase("drone", "shieldRecharge", "self")]
    [TestCase("drone", "disruptiveExplosion", "mechanical")]
    [TestCase("kit", "shieldBlock", "self")]
    [TestCase("kit", "disrupted", "mechanical")]
    [TestCase("kit", "raiseHealth", "ship")]
    public void ConsumableLeavesSharedTargetingProfileIntact(string category, string skill, string targetingId)
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "consumable.yml") return;
            var item = GameplayTestData.Find((JArray)document["Items"]!, "repair_drone");
            item["CategoryId"] = category;
            if (category == "kit") item.Remove("Targets");
            else item["Targets"] = new JArray("Enemy");
            if (skill == "disruptiveExplosion") item["AffectedTargets"] = new JArray("Enemy");
            item["Abilities"]![0]!["AbilityId"] = skill;
        });
        var consumable = (ConsumableItemDefinition)data.Items.GetById("repair_drone");
        Assert.That(consumable.CategoryId, Is.EqualTo(category));
        Assert.That(consumable.Targets, Is.EqualTo(category == "kit" ? TargetCategories.Self : TargetCategories.Enemy));
        if (skill == "disruptiveExplosion")
        {
            Assert.That(consumable.AffectedTargets, Is.EqualTo(TargetCategories.Enemy));
            Assert.That(data.AbilityDefinitions.GetById(skill).AffectedTargets, Is.EqualTo(TargetCategories.Enemy));
        }
        Assert.That(data.AbilityDefinitions.GetById(skill).TargetingId, Is.EqualTo(targetingId));
    }

    [TestCase("disruptiveExplosion", false)]
    [TestCase("raiseHealth", true)]
    public void DroneAreaTargetsMustMatchTheAbilityEffect(string skill, bool addAreaTargets)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "consumable.yml") return;
            var item = GameplayTestData.Find((JArray)document["Items"]!, "repair_drone");
            item["Targets"] = new JArray("Enemy");
            item["Abilities"]![0]!["AbilityId"] = skill;
            if (addAreaTargets) item["AffectedTargets"] = new JArray();
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("consumable.yml"));
        Assert.That(error.Message, Does.Contain("repair_drone").And.Contain("AffectedTargets"));
    }

    [TestCase("ToolSlots", "0")]
    [TestCase("ToolSlots", "10")]
    [TestCase("ToolSlots", "2.5")]
    [TestCase("PulseInterval", "0")]
    [TestCase("PulseInterval", "0.001")]
    [TestCase("EfficiencyPercent", "101")]
    [TestCase("EnergyPerSec", "-1")]
    [TestCase("DeliveryType", "\"Projectile\"")]
    [TestCase("Targets", "['Enemy']")]
    [TestCase("Targets", "['Neutral', 'Self']")]
    public void InvalidMiningConfigurationIsRejected(string field, string value)
    {
        var document = GameplayTestData.Read("items/mining_laser.yml", "items/mining_laser.schema.yml");
        document["Items"]![0]![field] = JToken.Parse(value);
        var categories = ItemCatalogueLoader.LoadCategories(Read, _ => null!);
        var weapons = GameplayTestData.LoadWeapons();
        Assert.Throws<ArgumentException>(() => ItemDefinitionParser.ParseItem(document["Items"]![0]!, categories.GetById, _ => null!, weapons));
    }

    [Test]
    public void ToolPresentationResolvesIndependentlyOfWeaponProfiles()
    {
        var data = GameplayTestData.Load();
        var item = new ItemEntity(default, data.Items.GetById("mining_laser_mk1"), 1);
        Assert.That(((ToolItemDefinition)item.ItemDefinition).Presentation, Is.SameAs(data.ToolPresentations.GetById("shader")));
        Assert.That(item.WeaponExecutionPlan, Is.Null);
        Assert.That(item.ToolRuntimeState, Is.Not.Null);
    }

    [Test]
    public void EquippedToolsContributeIdleDemandButNotFiringDemandToEquipmentStats()
    {
        var data = GameplayTestData.Load();
        var slots = EquipmentSlotDefinition.Defaults;
        var entities = new ItemEntity?[slots.Count];
        var mining = data.Items.GetById("mining_laser_mk1");
        for (var index = 0; index < slots.Count; index++)
            if (slots[index].AcceptedCategory == "mining_lasers")
            {
                entities[index] = new ItemEntity(default, mining, 1);
                break;
            }
        var ship = data.Ships.GetById("fighter");
        var stats = EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, entities, slots);
        Assert.That(stats.EnergyConsumption, Is.EqualTo(5));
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
