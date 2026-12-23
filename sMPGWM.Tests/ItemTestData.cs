using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests;

internal static class ItemTestData
{
    internal static Dictionary<string, ItemCategoryDefinition> ParseCategories(JObject document,
        Func<string, IconDefinition> resolveIcon)
    {
        var source = ItemCatalogueLoader.CategorySource;
        ValidateFixture(document, source);
        ItemDefinitionParser.DropPath(document, "DefaultDropTexturePath");
        var result = new Dictionary<string, ItemCategoryDefinition>(StringComparer.Ordinal);
        foreach (var definition in CatalogueParser.Parse(document, source,
                     row => ItemDefinitionParser.ParseCategory(row, resolveIcon)))
            result.Add(definition.Id, definition);
        return result;
    }

    internal static Dictionary<string, ItemDefinition> ParseItems(JObject document,
        Dictionary<string, ItemCategoryDefinition> categories, Func<string, IconDefinition> resolveIcon)
    {
        var source = new CatalogueSource("ItemFixture.yml", "items/item_schema.yml", "Items");
        ValidateFixture(document, source);
        var result = new Dictionary<string, ItemDefinition>(StringComparer.Ordinal);
        var weapons = GameplayTestData.LoadWeapons();
        foreach (var definition in CatalogueParser.Parse(document, source,
                     row => ItemDefinitionParser.ParseItem(row, id => categories[id], resolveIcon, weapons)))
        {
            EquipmentStatCalculator.Precompile(definition);
            result.Add(definition.Id, definition);
        }
        return result;
    }

    private static void ValidateFixture(JObject document, CatalogueSource source)
    {
        foreach (var property in document.Properties())
            if (property.Name != "SchemaVersion" && property.Name != "Version" && property.Name != source.RootKey &&
                !(source == ItemCatalogueLoader.CategorySource && property.Name == "DefaultDropTexturePath"))
                throw new ArgumentException($"{source.FileName}: unexpected field '{property.Name}'.");
        GameDataVersion.Require(document);
        if (source.RootKey == "Categories" && document[source.RootKey] is JArray { Count: 0 })
            throw new ArgumentException("Categories: expected at least one category.");
    }
}
