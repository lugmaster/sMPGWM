using Newtonsoft.Json.Linq;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;
using static sMPGWM.Tests.ItemSystem.ItemSchemaTestData;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemRegistryTests
{
    [Test]
    public void ItemsInheritTheCategoryStackLimitUntilOverridden()
    {
        const string schema = "items/item_category_schema.yml";
        var categories = GameplayTestData.Read("items/item_category_definitions.yml", schema);
        var category = GameplayTestData.Find((JArray)categories["Categories"]!, "resource");
        category.Remove("CanStack");
        category["StackLimit"] = 7;
        AssertSchema(categories, schema, true);
        var definitions = ItemTestData.ParseCategories(categories, _ => null!);
        var document = OneItem("resources", "mixed_gases");
        var item = (JObject)document["Items"]![0]!;
        item.Remove("StackLimit");
        AssertLimit(7);
        item["CanStack"] = false;
        AssertLimit(1);
        item["CanStack"] = true;
        AssertLimit(int.MaxValue);
        item["StackLimit"] = 2;
        AssertSchema(document, "items/resources.schema.yml", false);
        item.Remove("CanStack");
        AssertLimit(2);
        item["StackLimit"] = int.MaxValue;
        AssertRejected(document, "resources");

        void AssertLimit(int limit)
        {
            var resolved = ItemTestData.ParseItems(document, definitions, _ => null!)["mixed_gases"];
            Assert.That(resolved.StackLimit, Is.EqualTo(limit));
            Assert.That(resolved.CanStack, Is.EqualTo(limit > 1));
        }
    }
}
