using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed class ItemCategoryDefinitions : DefinitionSet<ItemCategoryDefinition>
{
    private readonly Dictionary<string, ItemCategoryDefinition> _firstByKind = new(StringComparer.Ordinal);

    public string DefaultDropTexturePath { get; }

    internal ItemCategoryDefinitions(ItemCategoryDefinition[] categories, string defaultDropTexturePath)
        : base(categories, ItemCatalogueLoader.CategorySource)
    {
        DefaultDropTexturePath = defaultDropTexturePath;
        foreach (var category in categories) _firstByKind.TryAdd(category.ItemKind, category);
    }

    internal ItemCategoryDefinition FirstForKind(string kind) => _firstByKind[kind];
}
