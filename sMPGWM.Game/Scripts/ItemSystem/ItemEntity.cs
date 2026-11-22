namespace sMPGWM.Scripts.ItemSystem;

public sealed record ItemEntity
{
    public ItemEntityId Id { get; }
    public ItemDefinition ItemDefinition { get; }
    public string DefinitionId => ItemDefinition.Id;
    public int Count { get; }
    public WeaponSystem.WeaponExecutionPlan? WeaponExecutionPlan { get; }
    public WeaponSystem.WeaponRuntimeState? WeaponRuntimeState { get; internal set; }
    public ToolSystem.ToolRuntimeState? ToolRuntimeState { get; internal set; }

    // Mutable execution state is not part of item placement/value equality.
    public bool Equals(ItemEntity? other) => other != null && Id == other.Id && ItemDefinition == other.ItemDefinition && Count == other.Count;
    public override int GetHashCode() => System.HashCode.Combine(Id, ItemDefinition, Count);

    internal ItemEntity(ItemEntityId id, ItemDefinition definition, int count)
    {
        Id = id;
        ItemDefinition = definition;
        Count = count;
        WeaponExecutionPlan = WeaponSystem.WeaponDefinitionCompiler.Prepare(definition);
        if (definition is WeaponItemDefinition weapon) WeaponRuntimeState = new(weapon.Supply);
        if (definition is ToolItemDefinition) ToolRuntimeState = new();
    }
}
