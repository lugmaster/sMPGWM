using System;
using System.Runtime.CompilerServices;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public static class WeaponDefinitionCompiler
{
    private static readonly ConditionalWeakTable<WeaponItemDefinition, WeaponExecutionPlan> Plans = new();

    public static WeaponExecutionPlan? Prepare(ItemDefinition definition)
    {
        if (definition is not WeaponItemDefinition weapon || weapon.DeliveryType != WeaponDeliveryType.HitScan) return null;
        return Plans.GetValue(weapon, Compile);
    }

    private static WeaponExecutionPlan Compile(WeaponItemDefinition weapon)
    {
        if (weapon.Presentation is not { Index: >= 0 and <= byte.MaxValue } ||
            !double.IsFinite(weapon.AttackSpeed) || weapon.AttackSpeed <= 0 || weapon.AttackSpeed > 60 ||
            !double.IsFinite(weapon.Range) || weapon.Range <= 0 || weapon.Range > float.MaxValue ||
            !double.IsFinite(weapon.Damage) || weapon.Damage < 0 ||
            !double.IsFinite(weapon.SpreadDegrees) || weapon.SpreadDegrees < 0 || weapon.SpreadDegrees > 360 ||
            weapon.Supply is not (AmmunitionSupplyDefinition or EnergySupplyDefinition))
            throw new ArgumentException("Unsupported executable weapon definition: " + weapon.Id);
        return new(weapon, weapon.Presentation.Index);
    }
}
