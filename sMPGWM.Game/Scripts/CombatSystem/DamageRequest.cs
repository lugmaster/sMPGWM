using System;

namespace sMPGWM.Scripts.CombatSystem;

public readonly record struct DamageRequest(double Damage, double ShieldDamageMultiplier, double ArmorPenetrationPercent)
{
    public bool IsValid => double.IsFinite(Damage) && Damage >= 0 &&
        double.IsFinite(ShieldDamageMultiplier) && ShieldDamageMultiplier > 0 &&
        double.IsFinite(ArmorPenetrationPercent) && ArmorPenetrationPercent <= 100;

    internal (double ShieldDamage, double RemainingDamage) SplitShield(double available)
    {
        if (available <= 0) return (0, Damage);
        var shieldDamage = Damage * ShieldDamageMultiplier;
        if (shieldDamage <= available) return (shieldDamage, 0);
        return (available, Math.Max(0, Damage - available / ShieldDamageMultiplier));
    }
}
