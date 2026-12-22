using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed class CraftingDependencies
{
    public static CraftingDependencies Empty { get; } = new(Array.Empty<CraftingRecipeDefinition>(), Array.Empty<int>());
    private readonly IReadOnlyList<CraftingRecipeDefinition> _recipes;
    private readonly Dictionary<string, int> _producers = new(StringComparer.Ordinal);

    internal CraftingDependencies(IReadOnlyList<CraftingRecipeDefinition> recipes, IReadOnlyList<int> allowedIndices)
    {
        _recipes = recipes;
        foreach (var index in allowedIndices)
        {
            var recipe = recipes[index];
            if (recipe.IsMultiOutput) continue;
            if (!_producers.TryAdd(recipe.Output.ItemId, index))
                throw new ArgumentException($"Crafting recipes '{recipes[_producers[recipe.Output.ItemId]].Id}' and '{recipe.Id}' " +
                    $"both produce '{recipe.Output.ItemId}' at this station; automatic crafting requires one producer per item.");
        }
        var visited = new byte[recipes.Count];
        foreach (var index in _producers.Values) Visit(index, visited);
    }

    public int GetRecipeIndex(string itemId) => _producers.GetValueOrDefault(itemId, -1);

    public CraftingRecipeDefinition GetRecipe(int index) => _recipes[index];

    private void Visit(int index, byte[] visited)
    {
        if (visited[index] == 2) return;
        if (visited[index] == 1) throw new ArgumentException($"Crafting dependency cycle includes recipe '{_recipes[index].Id}'.");
        visited[index] = 1;
        foreach (var component in _recipes[index].RequiredComponents)
        {
            var producer = GetRecipeIndex(component.ItemId);
            if (producer >= 0) Visit(producer, visited);
        }
        visited[index] = 2;
    }
}
