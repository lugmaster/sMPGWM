using Newtonsoft.Json.Linq;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemDescriptionTests
{
    [TestCaseSource(typeof(ItemSchemaTestData), nameof(ItemSchemaTestData.Categories))]
    public void EveryItemSchemaRequiresNonblankDescriptions(string category)
    {
        var document = ItemSchemaTestData.Read(category);
        var row = (JObject)document["Items"]![0]!;
        foreach (var mutation in new[] { "missing", "blank" })
        {
            Invalidate(row, mutation);
            AssertRejected(document, $"items/{category}.schema.yml");
            AssertRejected(document, "items/item_schema.yml");
        }
    }

    [TestCase("missing")]
    [TestCase("null")]
    [TestCase("empty")]
    [TestCase("blank")]
    [TestCase("number")]
    public void ParsersRejectInvalidDescriptionsAtTheLoadingBoundary(string mutation)
    {
        var categoryDocument = GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml");
        var categories = ItemTestData.ParseCategories(categoryDocument, _ => null!);
        Invalidate((JObject)categoryDocument["Categories"]![0]!, mutation);
        AssertRejected(categoryDocument, "items/item_category_schema.yml");
        var categoryError = Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(categoryDocument, _ => null!));
        Assert.That(categoryError!.Message, Does.Contain("Description"));

        var document = GameplayTestData.Read("items/resources.yml", "items/resources.schema.yml");
        Invalidate((JObject)document["Items"]![0]!, mutation);
        AssertRejected(document, "items/resources.schema.yml");
        AssertRejected(document, "items/item_schema.yml");
        var itemError = Assert.Catch<ArgumentException>(() => ItemTestData.ParseItems(document, categories, _ => null!));
        Assert.That(itemError!.Message, Does.Contain("Description"));
    }

    private static void Invalidate(JObject row, string mutation)
    {
        switch (mutation)
        {
            case "missing": row.Remove("Description"); break;
            case "null": row["Description"] = null; break;
            case "empty": row["Description"] = ""; break;
            case "blank": row["Description"] = " \t\r\n"; break;
            case "number": row["Description"] = 42; break;
        }
    }

    private static void AssertRejected(JObject document, string schema)
    {
        var result = ItemSchemaTestData.AssertSchema(document, schema, false);
        if (schema != "items/item_schema.yml") Assert.That(result.Error!.Message, Does.Contain("Description"));
    }
}
