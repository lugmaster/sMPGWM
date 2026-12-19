using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;
using static sMPGWM.Tests.ItemSystem.ItemSchemaTestData;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemIconSchemaTests
{
    private const string CategorySchema = "items/item_category_schema.yml";
    private const string FirstSetKey = "IconsOne.Software.WarningSignCircleQuestionMarkHelp";
    private const string SecondSetKey = "IconsTwo.Andymeneely.PoliceBadge";

    [TestCase("Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("iconsone.Software.WarningSignCircleQuestionMarkHelp")]
    [TestCase("IconsTwo.Andymeneely.PoliceBadge\n")]
    public void ItemsAndCategoriesRejectMalformedIconKeys(string key)
    {
        var document = OneItem("engine");
        document["Items"]![0]!["Icon"] = key;
        AssertRejected(document, "engine");

        var categories = GameplayTestData.Read("items/item_category_definitions.yml", CategorySchema);
        categories["Categories"]![0]!["Icon"] = key;
        AssertSchema(categories, CategorySchema, false);
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(categories, _ => null!));
    }

    [Test]
    public void OnlyToolsAllowActiveItemIcons()
    {
        var document = OneItem("engine");
        document["Items"]![0]!["ActiveIcon"] = SecondSetKey;
        AssertRejected(document, "engine");
    }

    [TestCase("mining_laser")]
    [TestCase("repairing_laser")]
    public void ToolActiveIconIsOptionalAndIndependentOfTheDefaultIcon(string category)
    {
        var document = OneItem(category);
        var row = (JObject)document["Items"]![0]!;
        var id = (string)row["Id"]!;
        row.Remove("ActiveIcon");
        Assert.That(((ToolItemDefinition)AssertAccepted(document, category)[id]).ActiveIcon, Is.Null);
        row["ActiveIcon"] = "BadIcon";
        AssertRejected(document, category);

        row["Icon"] = FirstSetKey;
        row["ActiveIcon"] = SecondSetKey;
        AssertSchema(document, $"items/{category}.schema.yml", true);
        var categories = ItemTestData.ParseCategories(GameplayTestData.Read("items/item_category_definitions.yml", CategorySchema), _ => null!);
        var icon = new IconDefinition();
        var activeIcon = new IconDefinition();
        var items = ItemTestData.ParseItems(document, categories, key => key == SecondSetKey ? activeIcon : icon);
        var tool = (ToolItemDefinition)items[id];
        Assert.That(tool.Icon, Is.SameAs(icon));
        Assert.That(tool.ActiveIcon, Is.SameAs(activeIcon));
    }

    [Test]
    public void ItemsInheritTheCategoryFallbackUnlessTheySpecifyAnIcon()
    {
        var category = GameplayTestData.Read("items/item_category_definitions.yml", CategorySchema);
        category["Categories"] = new JArray(GameplayTestData.Find((JArray)category["Categories"]!, "engine"));
        var row = (JObject)category["Categories"]![0]!;
        row.Remove("Icon");
        AssertSchema(category, CategorySchema, true);
        var fallback = new IconDefinition();
        var categories = ItemTestData.ParseCategories(category, key =>
        {
            Assert.That(key, Is.EqualTo(FirstSetKey));
            return fallback;
        });
        row["Icon"] = null;
        AssertSchema(category, CategorySchema, false);
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(category, _ => fallback));

        var document = OneItem("engine");
        var item = (JObject)document["Items"]![0]!;
        var explicitIcon = new IconDefinition();
        item.Remove("Icon");
        AssertIcon(fallback);
        item["Icon"] = null;
        AssertIcon(fallback);
        item["Icon"] = SecondSetKey;
        AssertIcon(explicitIcon);

        void AssertIcon(IconDefinition expected)
        {
            AssertSchema(document, "items/engine.schema.yml", true);
            var items = ItemTestData.ParseItems(document, categories, key =>
            {
                Assert.That(key, Is.EqualTo(SecondSetKey));
                return explicitIcon;
            });
            Assert.That(items[(string)item["Id"]!].Icon, Is.SameAs(expected));
        }
    }
}
