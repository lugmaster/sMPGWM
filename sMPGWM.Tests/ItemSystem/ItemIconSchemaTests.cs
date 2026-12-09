using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using static sMPGWM.Tests.ItemSystem.ItemSchemaTestData;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemIconSchemaTests
{
    private const string FirstSetKey = "IconsOne.Software.WarningSignCircleQuestionMarkHelp";
    private const string SecondSetKey = "IconsTwo.Andymeneely.PoliceBadge";

    [Test]
    public void EveryItemSchemaUsesTheSameOptionalIconContract()
    {
        var canonical = ReadSchema("items/engine.schema.yml")["properties"]!["Items"]!["items"]!;
        var icon = canonical["properties"]!["Icon"]!;
        var combined = ReadSchema("items/item_schema.yml");
        foreach (var source in ItemCatalogueLoader.ItemSources)
        {
            var item = ReadSchema(source.DefaultDirectory + source.SchemaName)["properties"]![source.RootKey]!["items"]!;
            var category = (string)item["properties"]!["CategoryId"]!["const"]!;
            JToken? branch = null;
            foreach (var reference in (JArray)combined["properties"]!["Items"]!["items"]!["oneOf"]!)
            {
                var name = ((string)reference["$ref"]!)["#/definitions/".Length..];
                var candidate = combined["definitions"]![name];
                if ((string?)candidate?["properties"]?["CategoryId"]?["const"] == category)
                {
                    branch = candidate;
                    break;
                }
            }
            Assert.That(branch, Is.Not.Null, category);
            foreach (var shape in new[] { item, branch! })
            {
                Assert.That(JToken.DeepEquals(shape["properties"]!["Icon"], icon), Is.True, source.SchemaName);
                foreach (var required in (JArray)shape["required"]!)
                    Assert.That((string?)required, Is.Not.EqualTo("Icon"), source.SchemaName);
            }
        }
    }

    [TestCase(FirstSetKey, true)]
    [TestCase(SecondSetKey, true)]
    [TestCase("Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("icons3.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("Icons1.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("icons1.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("icons2.Andymeneely.PoliceBadge", false)]
    [TestCase("iconsone.Software.WarningSignCircleQuestionMarkHelp", false)]
    [TestCase("IconsOne.Software", false)]
    [TestCase("IconsOne.Software.WarningSignCircleQuestionMarkHelp.Extra", false)]
    [TestCase("IconsTwo.Andymeneely.PoliceBadge\n", false)]
    [TestCase("", false)]
    [TestCase(" ", false)]
    [TestCase("MissingGroup", false)]
    [TestCase(".MissingGroup", false)]
    [TestCase("IconsOne.Software.", false)]
    [TestCase("IconsOne.Software.Invalid.Key", false)]
    [TestCase("IconsOne.Software.WarningSignCircleQuestionMarkHelp\n", false)]
    public void IconKeysAgreeBetweenSchemasAndParsers(string key, bool valid)
    {
        var document = Read("engine");
        document["Items"]![0]!["Icon"] = key;
        AssertSchemaAndParser(document, "engine", valid);

        var categories = GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml");
        categories["Categories"]![0]!["Icon"] = key;
        AssertSchema(categories, "items/item_category_schema.yml", valid);
        if (valid) Assert.DoesNotThrow(() => ItemTestData.ParseCategories(categories, _ => null!));
        else Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(categories, _ => null!));
    }

    [TestCaseSource(typeof(ItemSchemaTestData), nameof(Categories))]
    public void ItemIconsInheritWhenAbsentOrNullAndResolveExplicitKeys(string category)
    {
        var categoryIcon = new IconDefinition();
        var explicitIcon = new IconDefinition();
        var categories = ItemTestData.ParseCategories(
            GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => categoryIcon);
        var document = Read(category);
        var row = (JObject)document["Items"]![0]!;
        document["Items"] = new JArray(row);
        row = (JObject)document["Items"]![0]!;
        var id = (string)row["Id"]!;
        for (var mode = 0; mode < 3; mode++)
        {
            if (mode == 0) row.Remove("Icon");
            else row["Icon"] = mode == 1 ? JValue.CreateNull() : new JValue(SecondSetKey);
            AssertSchema(document, $"items/{category}.schema.yml", true);
            AssertSchema(document, "items/item_schema.yml", true);
            var resolved = 0;
            var items = ItemTestData.ParseItems(document, categories, key =>
            {
                Assert.That(key, Is.EqualTo(SecondSetKey));
                resolved++;
                return explicitIcon;
            });
            Assert.That(items[id].Icon, Is.SameAs(mode == 2 ? explicitIcon : categoryIcon));
            Assert.That(resolved, Is.EqualTo(mode == 2 ? 1 : 0));
        }
    }

    [Test]
    public void CategoryIconsUseFallbackOnlyWhenAbsent()
    {
        var document = GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml");
        var row = (JObject)document["Categories"]![0]!;
        document["Categories"] = new JArray(row);
        row = (JObject)document["Categories"]![0]!;
        row.Remove("Icon");
        AssertSchema(document, "items/item_category_schema.yml", true);
        var fallback = new IconDefinition();
        var categories = ItemTestData.ParseCategories(document, key =>
        {
            Assert.That(key, Is.EqualTo(FirstSetKey));
            return fallback;
        });
        Assert.That(categories[(string)row["Id"]!].Icon, Is.SameAs(fallback));
        row["Icon"] = null;
        AssertSchema(document, "items/item_category_schema.yml", false);
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(document, _ => fallback));
    }

    private static JObject ReadSchema(string path)
    {
        var result = YamlParser.ParseToken(File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", path)), path);
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        return (JObject)result.Value!;
    }
}
