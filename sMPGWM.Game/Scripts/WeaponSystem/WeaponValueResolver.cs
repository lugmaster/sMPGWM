using System;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public static class WeaponValueResolver
{
    public static EffectiveWeaponValues Resolve(EnemyWeaponDefinition weapon) =>
        Resolve(weapon.AmmoCapacity, weapon.Damage, weapon.AttackSpeed, weapon.ReloadDuration);

    public static EffectiveWeaponValues Resolve(WeaponItemDefinition weapon, StatsController stats)
    {
        var damage = stats.ResolveWeaponValue(ShipStat.WeaponDamage, weapon.Damage);
        var rate = Math.Min(SimulationTiming.StepsPerSecond,
            stats.ResolveWeaponValue(ShipStat.WeaponAttackSpeed, weapon.AttackSpeed));
        var milliseconds = weapon.Supply is AmmunitionSupplyDefinition ammo
            ? stats.ResolveWeaponValue(ShipStat.WeaponReloadDuration, ammo.ReloadDurationMs) : 0;
        return Resolve(weapon, damage, rate, milliseconds);
    }

    internal static EffectiveWeaponValues Resolve(WeaponItemDefinition weapon, double damage, double rate, double milliseconds) =>
        Resolve(weapon.Supply is AmmunitionSupplyDefinition ammo ? ammo.AmmoCapacity : 0, damage, rate, milliseconds);

    private static EffectiveWeaponValues Resolve(int capacity, double damage, double rate, double milliseconds)
    {
        rate = Math.Min(SimulationTiming.StepsPerSecond, rate);
        if (rate > 0 && SimulationTiming.StepsPerSecond / rate >= SnapshotEnvelope.MaxTick)
            throw new InvalidOperationException("Weapon cadence exceeds the supported tick domain.");
        var reload = 0L;
        if (capacity > 0)
        {
            if (Math.Ceiling(milliseconds * SimulationTiming.StepsPerSecond / 1000d) >= SnapshotEnvelope.MaxTick)
                throw new InvalidOperationException("Weapon reload duration exceeds the supported tick domain.");
            reload = Math.Max(1, SimulationTiming.MillisecondsToTicks(milliseconds));
        }
        return new(damage, rate, capacity, reload, WeaponSustainedDps.Calculate(damage, rate, capacity, reload));
    }
}
