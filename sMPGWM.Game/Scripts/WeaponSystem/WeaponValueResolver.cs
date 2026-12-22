using System;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public static class WeaponValueResolver
{
    public static EffectiveWeaponValues Resolve(EnemyWeaponDefinition weapon) => weapon.SupplyMode switch
    {
        EnemyWeaponSupplyMode.Ammunition when weapon.AmmoCapacity > 0 && weapon.ReloadDuration > 0 =>
            Resolve(weapon.AmmoCapacity, weapon.Damage, weapon.AttackSpeed, weapon.ReloadDuration,
                weapon.ShieldDamageMultiplier, weapon.HullDamageMultiplier, weapon.ArmorPenetrationPercent),
        EnemyWeaponSupplyMode.Energy when weapon.AmmoCapacity == 0 && weapon.ReloadDuration == 0 =>
            Resolve(0, weapon.Damage, weapon.AttackSpeed, 0,
                weapon.ShieldDamageMultiplier, weapon.HullDamageMultiplier, weapon.ArmorPenetrationPercent),
        _ => throw new InvalidOperationException("Enemy AmmoCapacity and ReloadDuration must match Weapon.SupplyMode.")
    };

    public static EffectiveWeaponValues Resolve(WeaponItemDefinition weapon, StatsController? stats = null) =>
        Resolve(new(weapon.Damage, weapon.ShieldDamageMultiplier, weapon.HullDamageMultiplier, weapon.ArmorPenetrationPercent),
            weapon.AttackSpeed, weapon.AllowArmorPenetrationModifiers, stats, weapon.Supply as AmmunitionSupplyDefinition);

    internal static EffectiveWeaponValues Resolve(TurretDefinition turret, StatsController? stats = null) =>
        Resolve(turret.DamageRequest, turret.AttackSpeed, turret.AllowArmorPenetrationModifiers, stats, null);

    private static EffectiveWeaponValues Resolve(DamageRequest request, double rate, bool allowPenetrationModifiers,
        StatsController? stats, AmmunitionSupplyDefinition? ammo)
    {
        var damage = stats?.ResolveWeaponValue(ShipStat.WeaponDamage, request.Damage) ?? request.Damage;
        rate = stats?.ResolveWeaponValue(ShipStat.WeaponAttackSpeed, rate) ?? rate;
        var milliseconds = ammo == null ? 0 :
            stats?.ResolveWeaponValue(ShipStat.WeaponReloadDuration, ammo.ReloadDurationMs) ?? ammo.ReloadDurationMs;
        var shieldBonus = stats?.ResolveWeaponValue(ShipStat.WeaponShieldDamage, 0) ?? 0;
        var penetration = allowPenetrationModifiers && stats != null
            ? stats.ResolveWeaponValue(ShipStat.WeaponArmorPenetration, request.ArmorPenetrationPercent)
            : request.ArmorPenetrationPercent;
        return Resolve(ammo?.AmmoCapacity ?? 0, damage, rate, milliseconds,
            request.ShieldDamageMultiplier + shieldBonus / 100, request.HullDamageMultiplier, penetration);
    }

    internal static EffectiveWeaponValues Resolve(WeaponItemDefinition weapon, double damage, double rate,
        double milliseconds, double shieldBonusPoints, double penetration) =>
        Resolve(weapon.Supply is AmmunitionSupplyDefinition ammo ? ammo.AmmoCapacity : 0, damage, rate, milliseconds,
            weapon.ShieldDamageMultiplier + shieldBonusPoints / 100, weapon.HullDamageMultiplier, penetration);

    private static EffectiveWeaponValues Resolve(int capacity, double damage, double rate, double milliseconds,
        double shieldMultiplier, double hullMultiplier, double penetration)
    {
        var request = new DamageRequest(damage, shieldMultiplier, hullMultiplier, Math.Min(100, penetration));
        if (!double.IsFinite(penetration) || !request.IsValid) throw new InvalidOperationException("Invalid weapon damage values.");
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
        return new(request, rate, capacity, reload, WeaponSustainedDps.Calculate(damage, rate, capacity, reload));
    }
}
