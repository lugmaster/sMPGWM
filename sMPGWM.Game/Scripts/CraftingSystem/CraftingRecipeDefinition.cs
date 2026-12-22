using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed record CraftingRecipeDefinition : GameplayDefinition
{
    public string CategoryId { get; }
    public CraftingComponentDefinition Output { get; }
    public IReadOnlyList<CraftingComponentDefinition> AdditionalOutputs { get; }
    public bool IsMultiOutput => AdditionalOutputs.Count != 0;
    public IReadOnlyList<CraftingComponentDefinition> RequiredComponents { get; }
    public double ProductionTime { get; }
    public long CraftingFee { get; }
    public ItemDefinition OutputDefinition { get; private set; } = null!;
    public IReadOnlyList<ItemDefinition> AdditionalOutputDefinitions { get; private set; } = Array.Empty<ItemDefinition>();
    public ItemCategoryDefinition OutputCategory { get; private set; } = null!;
    public IReadOnlyList<ItemDefinition> ComponentDefinitions { get; private set; } = Array.Empty<ItemDefinition>();

    internal void PrepareDisplay(DefinitionSet<ItemDefinition> items, DefinitionSet<ItemCategoryDefinition> categories)
    {
        OutputDefinition = items.GetById(Output.ItemId);
        OutputCategory = categories.GetById(OutputDefinition.CategoryId);
        ComponentDefinitions = Resolve(RequiredComponents);
        if (IsMultiOutput) AdditionalOutputDefinitions = Resolve(AdditionalOutputs);

        IReadOnlyList<ItemDefinition> Resolve(IReadOnlyList<CraftingComponentDefinition> components)
        {
            var definitions = new ItemDefinition[components.Count];
            for (var index = 0; index < definitions.Length; index++) definitions[index] = items.GetById(components[index].ItemId);
            return Array.AsReadOnly(definitions);
        }
    }

    internal CraftingRecipeDefinition(string id, string displayName, string description, string categoryId,
        CraftingComponentDefinition output, CraftingComponentDefinition[] requiredComponents,
        double productionTime, long craftingFee, CraftingComponentDefinition[]? additionalOutputs = null)
        : base(id, displayName, description, null)
    {
        CategoryId = categoryId;
        Output = output;
        AdditionalOutputs = additionalOutputs is { Length: > 0 }
            ? Array.AsReadOnly((CraftingComponentDefinition[])additionalOutputs.Clone())
            : Array.Empty<CraftingComponentDefinition>();
        RequiredComponents = Array.AsReadOnly((CraftingComponentDefinition[])requiredComponents.Clone());
        ProductionTime = productionTime;
        CraftingFee = craftingFee;
    }
}
