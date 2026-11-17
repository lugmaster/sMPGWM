using System.Collections.Generic;

namespace sMPGWM.Scripts.StatSystem;

public sealed record StatBreakdown(ShipStat Stat, double BaseValue, double BaseFlatModifier, bool Available,
    IReadOnlyList<StatBreakdownEntry> Modifiers, double EffectiveValue)
{
    public IReadOnlyList<EquipmentStatContribution> EquipmentContributions { get; init; } =
        System.Array.Empty<EquipmentStatContribution>();
}
