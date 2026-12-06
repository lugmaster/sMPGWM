using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

internal static class CraftingRecipeValidator
{
    internal static void Validate(CraftingRecipeDefinition recipe, DefinitionSet<ItemDefinition> items,
        DefinitionSet<ItemCategoryDefinition> categories)
    {
        if (!categories.TryGetById(recipe.CategoryId, out _))
            throw new ArgumentException($"Recipe '{recipe.Id}' references unknown CategoryId '{recipe.CategoryId}'.");
        var outputItem = RequireItem(recipe.Output, items);
        if (outputItem is ResourceItemDefinition)
            throw new ArgumentException($"Recipe '{recipe.Id}' cannot produce resource '{recipe.Output.ItemId}'.");
        if (outputItem.CategoryId != recipe.CategoryId)
            throw new ArgumentException($"Recipe '{recipe.Id}' CategoryId '{recipe.CategoryId}' does not match output '{recipe.Output.ItemId}'.");
        if (recipe.RequiredComponents.Count == 0)
            throw new ArgumentException($"Recipe '{recipe.Id}' requires at least one resource, material, or product component.");
        var ingredientIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in recipe.RequiredComponents)
        {
            var item = RequireItem(component, items);
            if (item is not (ResourceItemDefinition or MaterialItemDefinition or ProductItemDefinition))
                throw new ArgumentException($"Recipe '{recipe.Id}' component '{component.ItemId}' must be a resource, material, or product.");
            if (!ingredientIds.Add(component.ItemId))
                throw new ArgumentException($"Recipe '{recipe.Id}' has duplicate component '{component.ItemId}'.");
            if (component.ItemId == recipe.Output.ItemId)
                throw new ArgumentException($"Recipe '{recipe.Id}' cannot require its own output '{recipe.Output.ItemId}'.");
        }
    }

    private static ItemDefinition RequireItem(CraftingComponentDefinition component, DefinitionSet<ItemDefinition> items)
    {
        if (!items.TryGetById(component.ItemId, out var item))
            throw new ArgumentException($"Unknown crafting item '{component.ItemId}'.");
        if (component.Quantity <= 0)
            throw new ArgumentException($"Crafting quantity must be positive for '{component.ItemId}'.");
        return item;
    }
}
