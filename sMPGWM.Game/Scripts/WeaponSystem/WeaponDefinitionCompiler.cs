using System;
using System.Runtime.CompilerServices;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public static class WeaponDefinitionCompiler
{
    private static readonly ConditionalWeakTable<WeaponItemDefinition, WeaponExecutionPlan> Plans = new();

    public static WeaponExecutionPlan? Prepare(ItemDefinition definition)
    {
        if (definition is not WeaponItemDefinition weapon) return null;
        return Plans.GetValue(weapon, Compile);
    }

    private static WeaponExecutionPlan Compile(WeaponItemDefinition weapon)
    {
        if (weapon.Presentation is not { Index: >= 0 and <= byte.MaxValue } ||
            weapon.Presentation.DeliveryType != weapon.DeliveryType ||
            (weapon.DeliveryType == WeaponDeliveryType.Projectile) != (weapon.Projectile != null) ||
            !double.IsFinite(weapon.AttackSpeed) || weapon.AttackSpeed <= 0 || weapon.AttackSpeed > SimulationTiming.StepsPerSecond ||
            weapon.DeliveryType == WeaponDeliveryType.HitScan && !(weapon.Range is > 0 and <= float.MaxValue) ||
            !double.IsFinite(weapon.Damage) || weapon.Damage < 0 ||
            !double.IsFinite(weapon.ArmorPenetrationPercent) ||
            !double.IsFinite(weapon.ShieldDamageMultiplier) || weapon.ShieldDamageMultiplier <= 0 ||
            !double.IsFinite(weapon.HullDamageMultiplier) || weapon.HullDamageMultiplier <= 0 ||
            !double.IsFinite(weapon.SpreadDegrees) || weapon.SpreadDegrees < 0 || weapon.SpreadDegrees > 360 ||
            weapon.Supply is not (AmmunitionSupplyDefinition or EnergySupplyDefinition))
            throw new ArgumentException("Unsupported executable weapon definition: " + weapon.Id);
        if (weapon.Projectile is not { } projectile) return new(weapon, weapon.Presentation.Index, 0, 0);
        var speed = (float)projectile.Speed;
        var seconds = projectile.MaxLifetimeMs / 1000;
        var duration = seconds * SimulationTiming.StepsPerSecond;
        if (!float.IsFinite(speed) || speed <= 0 || !(duration is > 0 and < SnapshotEnvelope.MaxTick) ||
            speed * seconds > float.MaxValue)
            throw new ArgumentException("Invalid projectile speed or flight duration: " + weapon.Id);
        return new(weapon, weapon.Presentation.Index, speed, duration);
    }
}
