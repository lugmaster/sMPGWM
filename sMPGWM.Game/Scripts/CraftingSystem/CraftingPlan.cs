namespace sMPGWM.Scripts.CraftingSystem;

public sealed class CraftingPlan
{
    internal Step[] Steps { get; }
    public CraftingComponentDefinition[] RequiredComponents { get; }
    public int TotalExecutions { get; }
    public long TotalFee { get; }
    public long TotalDurationTicks { get; }

    internal CraftingPlan(Step[] steps, CraftingComponentDefinition[] components, int executions, long fee, long duration)
    {
        Steps = steps;
        RequiredComponents = components;
        TotalExecutions = executions;
        TotalFee = fee;
        TotalDurationTicks = duration;
    }

    internal readonly record struct Step(CraftingRecipeDefinition Recipe, int Amount, long ReservedOutputQuantity);
}
