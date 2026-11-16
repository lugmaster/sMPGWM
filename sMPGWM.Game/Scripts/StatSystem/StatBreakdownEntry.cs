namespace sMPGWM.Scripts.StatSystem;

public readonly record struct StatBreakdownEntry(StatContributionSource Source, StatModifierOperation Operation,
    double Value, bool Active);
