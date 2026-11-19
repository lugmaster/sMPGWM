using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal sealed record SupportedBehaviour(BehaviourDefinition Definition, long DurationTicks, double Flat, double Fraction)
{
    internal StatModifier[] Modifiers { get; init; } =
    {
        new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, Flat),
        new(ShipStat.ShieldCapacity, StatModifierOperation.Increased, Fraction)
    };
}
