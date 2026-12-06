using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed record CraftingRecipeDefinition : GameplayDefinition
{
    public string CategoryId { get; }
    public CraftingComponentDefinition Output { get; }
    public IReadOnlyList<CraftingComponentDefinition> RequiredComponents { get; }

    internal CraftingRecipeDefinition(string id, string displayName, string description, string categoryId,
        CraftingComponentDefinition output, CraftingComponentDefinition[] requiredComponents)
        : base(id, displayName, description, null)
    {
        CategoryId = categoryId;
        Output = output;
        RequiredComponents = Array.AsReadOnly((CraftingComponentDefinition[])requiredComponents.Clone());
    }
}
