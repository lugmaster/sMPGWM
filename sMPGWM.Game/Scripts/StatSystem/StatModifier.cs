namespace sMPGWM.Scripts.StatSystem;

public readonly record struct StatModifier(ShipStat Stat, StatModifierOperation Operation, double Value);
