using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed record CraftingRecipeDefinition : GameplayDefinition
{
    public string CategoryId { get; }
    public CraftingComponentDefinition Output { get; }
    public IReadOnlyList<CraftingComponentDefinition> RequiredComponents { get; }
    public double ProductionTime { get; }
    public long CraftingFee { get; }
    public ItemDefinition OutputDefinition { get; private set; } = null!;
    public ItemCategoryDefinition OutputCategory { get; private set; } = null!;
    public IReadOnlyList<ItemDefinition> ComponentDefinitions { get; private set; } = Array.Empty<ItemDefinition>();

    internal void PrepareDisplay(DefinitionSet<ItemDefinition> items, DefinitionSet<ItemCategoryDefinition> categories)
    {
        OutputDefinition = items.GetById(Output.ItemId);
        OutputCategory = categories.GetById(OutputDefinition.CategoryId);
        var components = new ItemDefinition[RequiredComponents.Count];
        for (var index = 0; index < components.Length; index++) components[index] = items.GetById(RequiredComponents[index].ItemId);
        ComponentDefinitions = Array.AsReadOnly(components);
    }

    internal CraftingRecipeDefinition(string id, string displayName, string description, string categoryId,
        CraftingComponentDefinition output, CraftingComponentDefinition[] requiredComponents,
        double productionTime, long craftingFee)
        : base(id, displayName, description, null)
    {
        CategoryId = categoryId;
        Output = output;
        RequiredComponents = Array.AsReadOnly((CraftingComponentDefinition[])requiredComponents.Clone());
        ProductionTime = productionTime;
        CraftingFee = craftingFee;
    }
}
