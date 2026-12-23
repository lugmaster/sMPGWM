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
        if (!double.IsFinite(recipe.ProductionTime) || recipe.ProductionTime <= 0)
            throw new ArgumentException($"Recipe '{recipe.Id}' ProductionTime must be finite and positive.");
        var durationTicks = Math.Ceiling(recipe.ProductionTime * CraftingService.TicksPerSecond);
        if (!double.IsFinite(durationTicks) || durationTicks >= (double)long.MaxValue)
            throw new ArgumentException($"Recipe '{recipe.Id}' ProductionTime exceeds the supported tick duration.");
        if (recipe.CraftingFee < 0)
            throw new ArgumentException($"Recipe '{recipe.Id}' CraftingFee cannot be negative.");
        var outputItem = RequireItem(recipe.Output, items);
        if (outputItem.CategoryId != recipe.CategoryId)
            throw new ArgumentException($"Recipe '{recipe.Id}' CategoryId '{recipe.CategoryId}' does not match output '{recipe.Output.ItemId}'.");
        var outputs = new HashSet<string>(StringComparer.Ordinal) { recipe.Output.ItemId };
        foreach (var output in recipe.AdditionalOutputs)
        {
            RequireItem(output, items);
            if (!outputs.Add(output.ItemId))
                throw new ArgumentException($"Recipe '{recipe.Id}' has duplicate output '{output.ItemId}'.");
        }
        if (recipe.RequiredComponents.Count == 0)
            throw new ArgumentException($"Recipe '{recipe.Id}' requires at least one component.");
        var ingredientIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in recipe.RequiredComponents)
        {
            RequireItem(component, items);
            if (outputs.Contains(component.ItemId))
                throw new ArgumentException($"Recipe '{recipe.Id}' cannot require its own output '{component.ItemId}'.");
            if (!ingredientIds.Add(component.ItemId))
                throw new ArgumentException($"Recipe '{recipe.Id}' has duplicate component '{component.ItemId}'.");
        }
    }

    private static ItemDefinition RequireItem(CraftingComponentDefinition component, DefinitionSet<ItemDefinition> items)
    {
        if (!items.TryGetById(component.ItemId, out var item))
            throw new ArgumentException($"Unknown crafting item '{component.ItemId}'.");
        if (item.CategoryId == "turret")
            throw new ArgumentException($"Mounted turret '{item.Id}' cannot be used in crafting.");
        if (component.Quantity <= 0)
            throw new ArgumentException($"Crafting quantity must be positive for '{component.ItemId}'.");
        return item;
    }
}
