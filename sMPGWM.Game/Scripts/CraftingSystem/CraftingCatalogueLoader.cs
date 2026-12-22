using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

internal static class CraftingCatalogueLoader
{
    internal static readonly CatalogueSource Source = new("crafting_recipe_definitions.yml",
        "crafting_recipe_definitions.schema.yml", "CraftingRecipeDefinitions",
        UserDirectory: "crafting/", DefaultDirectory: "crafting/");

    internal static DefinitionSet<CraftingRecipeDefinition> Load(Func<CatalogueSource, JObject> read,
        DefinitionSet<ItemDefinition> items, DefinitionSet<ItemCategoryDefinition> categories) =>
        new(CatalogueParser.Load(new Catalogue<CraftingRecipeDefinition>(Source,
            row =>
            {
                var recipe = Parse(row);
                CraftingRecipeValidator.Validate(recipe, items, categories);
                recipe.PrepareDisplay(items, categories);
                return recipe;
            }), read), Source);

    private static CraftingRecipeDefinition Parse(JToken row) =>
        new((string)row["Id"]!, (string)row["DisplayName"]!, (string)row["Description"]!,
            (string)row["CategoryId"]!, ParseComponent(row["Output"]!), ParseComponents((JArray)row["RequiredComponents"]!),
            (double)row["ProductionTime"]!, (long)row["CraftingFee"]!,
            row["AdditionalOutputs"] is { } outputs ? ParseComponents((JArray)outputs) : null);

    private static CraftingComponentDefinition[] ParseComponents(JArray rows)
    {
        var components = new CraftingComponentDefinition[rows.Count];
        for (var i = 0; i < components.Length; i++)
            components[i] = ParseComponent(rows[i]);
        return components;
    }

    private static CraftingComponentDefinition ParseComponent(JToken row) =>
        new((string)row["ItemId"]!, (long)row["Quantity"]!);
}
