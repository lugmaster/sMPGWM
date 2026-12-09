using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.ItemSystem;

internal static class ItemSchemaTestData
{
    internal static readonly string[] Categories = CreateCategories();

    private static string[] CreateCategories()
    {
        var sources = ItemCatalogueLoader.ItemSources;
        var categories = new List<string>();
        foreach (var source in sources)
            if (source.RootKey == "Items")
                categories.Add(Path.GetFileNameWithoutExtension(source.FileName));
        return categories.ToArray();
    }

    internal static JObject Read(string category) =>
        GameplayTestData.Read($"items/{category}.yml", $"items/{category}.schema.yml");

    internal static Dictionary<string, ItemDefinition> Parse(JObject document)
    {
        var categories = ItemTestData.ParseCategories(
            GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        return ItemTestData.ParseItems(document, categories, _ => null!);
    }

    internal static LoadResult<JToken> AssertSchema(JObject document, string schema, bool valid) =>
        AssertSchemaText(document.ToString(), schema, valid);

    internal static LoadResult<JToken> AssertSchemaText(string text, string schema, bool valid)
    {
        var result = YamlParser.ValidateAndReturn(text,
            File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", schema)), "test", schema);
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.EqualTo(valid), $"{schema}: {text}\n{result.Error?.ToDisplayString()}");
        return result;
    }

    internal static Dictionary<string, ItemDefinition> AssertAccepted(JObject document, string category)
    {
        AssertSchemas(document, category, true);
        return Parse(document);
    }

    internal static void AssertRejected(JObject document, string category)
    {
        AssertSchemas(document, category, false);
        Assert.Catch<ArgumentException>(() => Parse(document), document.ToString());
    }

    internal static void AssertSchemaAndParser(JObject document, string category, bool valid)
    {
        if (valid) AssertAccepted(document, category);
        else AssertRejected(document, category);
    }

    private static void AssertSchemas(JObject document, string category, bool valid)
    {
        AssertSchema(document, $"items/{category}.schema.yml", valid);
        AssertSchema(document, "items/item_schema.yml", valid);
    }
}
