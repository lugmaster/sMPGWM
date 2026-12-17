using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ItemSystem;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;

namespace sMPGWM.Tests.ItemSystem;

internal static class ItemSchemaTestData
{
    internal static JObject Read(string category) =>
        GameplayTestData.Read($"items/{category}.yml", $"items/{category}.schema.yml");

    internal static JObject OneItem(string category, string? id = null)
    {
        var document = Read(category);
        var items = (JArray)document["Items"]!;
        document["Items"] = new JArray(id == null ? items[0]! : GameplayTestData.Find(items, id));
        return document;
    }

    internal static Dictionary<string, ItemDefinition> Parse(JObject document)
    {
        var categories = ItemTestData.ParseCategories(
            GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        return ItemTestData.ParseItems(document, categories, _ => null!);
    }

    internal static Dictionary<string, ItemDefinition> AssertAccepted(JObject document, string category)
    {
        AssertSchema(document, $"items/{category}.schema.yml", true);
        return Parse(document);
    }

    internal static void AssertRejected(JObject document, string category)
    {
        AssertSchema(document, $"items/{category}.schema.yml", false);
        Assert.Catch<ArgumentException>(() => Parse(document), document.ToString());
    }
}
