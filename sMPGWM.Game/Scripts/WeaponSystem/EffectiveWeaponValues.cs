using System;
using sMPGWM.Scripts.CombatSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public readonly record struct EffectiveWeaponValues(DamageRequest DamageRequest, double AttackSpeed, int MagazineCapacity,
    long ReloadDurationTicks, double SustainedDps)
{
    public double Damage => DamageRequest.Damage;
    public double ShieldDamageMultiplier => DamageRequest.ShieldDamageMultiplier;
    public double HullDamageMultiplier => DamageRequest.HullDamageMultiplier;
    public double ArmorPenetrationPercent => DamageRequest.ArmorPenetrationPercent;

    internal EffectiveWeaponValues PairedWith(in EffectiveWeaponValues other, double bonusPercent)
    {
        var rate = Math.Min(AttackSpeed, other.AttackSpeed);
        var damage = Damage * (1 + bonusPercent / 100);
        return this with
        {
            DamageRequest = DamageRequest with { Damage = damage },
            AttackSpeed = rate,
            SustainedDps = WeaponSustainedDps.CalculatePair(damage, rate, this, other)
        };
    }
}
