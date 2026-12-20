namespace sMPGWM.Scripts.AbilitySystem;

public sealed record AbilityStackingPolicy(
    StackMode Mode = StackMode.IndependentStacks,
    int MaxStacks = ShipSystem.ShipRuntime.MaxBehaviours)
{
    internal static readonly AbilityStackingPolicy Default = new();
    internal bool Independent => Mode == StackMode.IndependentStacks;
}
