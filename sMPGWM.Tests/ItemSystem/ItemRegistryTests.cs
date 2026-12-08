using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.ItemSystem;

[TestFixture]
public class ItemRegistryTests
{
    [Test]
    public void PackagedYamlLoadsFinalDefinitionsWithResolvedCategoryNamesAndIcons()
    {
        var categories = ItemTestData.ParseCategories(Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var document = Read("ItemDefinitions.yml", "items/item_schema.yml");
        var items = ItemTestData.ParseItems(document, categories, _ => null!);
        Assert.That(items.Count, Is.EqualTo(((JArray)document["Items"]!).Count));
        Assert.That(items["mock_standard_medium_weapon"].CategoryId, Is.EqualTo("medium_weapon"));
        Assert.That(items["mock_advanced_medium_weapon"].CategoryId, Is.EqualTo("medium_weapon"));
        Assert.That(((WeaponFixtureItemDefinition)items["basic_weapon_fixture"]).WeaponSlots, Is.EqualTo(3));
        Assert.That(items["basic_weapon_fixture"].Mass, Is.EqualTo(20));
        Assert.That(((WeaponFixtureItemDefinition)items["advanced_weapon_fixture"]).WeaponSlots, Is.EqualTo(9));
        Assert.That(items["advanced_weapon_fixture"].Mass, Is.EqualTo(30));
        Assert.That(items["lithium_graphite_battery"], Is.TypeOf<BatteryItemDefinition>());
        Assert.That(items["lithium_graphene_battery"], Is.TypeOf<BatteryItemDefinition>());
        Assert.That(typeof(WeaponFixtureItemDefinition).GetProperty("EnergyConsumption"), Is.Null);
        Assert.That(items["ion_thruster"].CanStack, Is.False);
        Assert.That(items["ion_thruster"].StackLimit, Is.EqualTo(1));
        Assert.That(items["mock_standard_consumable"].CanStack, Is.True);
        Assert.That(items["mock_standard_consumable"].StackLimit, Is.EqualTo(10));
        Assert.That(items["mock_standard_consumable"].CategoryName, Is.EqualTo(categories["consumable"].DisplayName));
    }

    [Test]
    public void MissingCategoryValuesAndMissingConsumableAbilitiesAreRejected()
    {
        var categories = ItemTestData.ParseCategories(Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var items = Read("ItemDefinitions.yml", "items/item_schema.yml");
        ((JObject)items["Items"]![0]!).Remove("Speed");
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseItems(items, categories, _ => null!));
        items = Read("ItemDefinitions.yml", "items/item_schema.yml");
        foreach (var item in items["Items"]!)
            if ((string?)item["CategoryId"] == "consumable") ((JObject)item).Remove("AbilityIds");
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseItems(items, categories, _ => null!));
    }

    [Test]
    public void DuplicateIdsAndUnknownCategoriesAreRejected()
    {
        var yaml = Read("items/item_category_definitions.yml", "items/item_category_schema.yml");
        ((JArray)yaml["Categories"]!).Add(yaml["Categories"]![0]!.DeepClone());
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(yaml, _ => null!));
        var items = Read("ItemDefinitions.yml", "items/item_schema.yml");
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseItems(items, new(), _ => null!));
    }

    [Test]
    public void NonstackableItemsCannotDeclareMultipleItemsPerStack()
    {
        var categories = ItemTestData.ParseCategories(Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var yaml = Read("ItemDefinitions.yml", "items/item_schema.yml");
        yaml["Items"]![0]!["StackLimit"] = 1;
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseItems(yaml, categories, _ => null!));
    }

    [TestCase("", true)]
    [TestCase("CanStack: true", true)]
    [TestCase("CanStack: false", true)]
    [TestCase("StackLimit: 2", true)]
    [TestCase("StackLimit: 2147483646", true)]
    [TestCase("StackLimit: 2147483647", false)]
    [TestCase("StackLimit: 0", false)]
    [TestCase("StackLimit: 1", false)]
    [TestCase("StackLimit: -1", false)]
    [TestCase("StackLimit: 2.5", false)]
    [TestCase("CanStack: true\n    StackLimit: 2", false)]
    public void StackingSchemas(string setting, bool valid)
    {
        var directory = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "../../../../sMPGWM.Game/assets/game_data"));
        foreach (var category in new[] { false, true })
        {
            var schema = category ? "items/item_category_schema.yml" : "items/item_schema.yml";
            var yaml = "Version: \"2.0\"\nSchemaVersion: \"2.0\"\n" + (category ? "Categories" : "Items") + ":\n  - Id: resource\n    DisplayName: Test\n    Description: Test\n" +
                (category ? "    TabCategoryId: resource\n" : "    CategoryId: resource\n    BaseValue: 20\n    Mass: 1\n") + "    " + setting;
            var result = YamlParser.ValidateAndReturn(yaml, File.ReadAllText(Path.Combine(directory, "schemas", schema)), "test", schema);
            Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
            Assert.That(result.IsSuccess, Is.EqualTo(valid), yaml);
        }
    }

    [Test]
    public void DefaultsAndOverridesResolveBeforeUse()
    {
        foreach (var categorySetting in new[] { "", "CanStack: true", "StackLimit: 7" })
        foreach (var itemSetting in new[] { "", "CanStack: false", "CanStack: true", "StackLimit: 2" })
        {
            string? iconKey = null;
            var categories = ItemTestData.ParseCategories((JObject)YamlParser.ParseToken(
                "Version: \"2.0\"\nSchemaVersion: \"2.0\"\nCategories:\n  - Id: resource\n    DisplayName: Test\n    Description: Resource category\n    TabCategoryId: resource\n    " + categorySetting, "test").Value!, key => { iconKey = key; return null!; });
            var items = ItemTestData.ParseItems((JObject)YamlParser.ParseToken(
                "Version: \"2.0\"\nSchemaVersion: \"2.0\"\nItems:\n  - Id: test\n    DisplayName: Test\n    Description: Resource item\n    CategoryId: resource\n    BaseValue: 20\n    Mass: 1\n    " + itemSetting, "test").Value!, categories, _ => null!);
            var expected = itemSetting switch
            {
                "CanStack: false" => 1,
                "CanStack: true" => int.MaxValue,
                "StackLimit: 2" => 2,
                _ => categorySetting == "CanStack: true" ? int.MaxValue : categorySetting == "StackLimit: 7" ? 7 : 1
            };
            Assert.That(items["test"].StackLimit, Is.EqualTo(expected));
            Assert.That(items["test"].CanStack, Is.EqualTo(expected > 1));
            Assert.That(iconKey, Is.EqualTo("IconsOne.Software.WarningSignCircleQuestionMarkHelp"));
            Assert.That(IconReferences.IsDefined(iconKey!), Is.True);
        }
    }

    [TestCase(-1d)]
    [TestCase(1.5d)]
    [TestCase(10d)]
    public void InvalidFixtureCapacityIsRejected(double capacity)
    {
        var categories = ItemTestData.ParseCategories(Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var yaml = Read("ItemDefinitions.yml", "items/item_schema.yml");
        foreach (var item in yaml["Items"]!)
            if ((string?)item["CategoryId"] == "weapon_fixture") item["WeaponSlots"] = capacity;
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseItems(yaml, categories, _ => null!));
    }

    private static JObject Read(string file, string schema) => GameplayTestData.Read(file, schema);
}
