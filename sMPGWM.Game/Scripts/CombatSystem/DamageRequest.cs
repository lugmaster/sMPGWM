using System;

namespace sMPGWM.Scripts.CombatSystem;

public readonly record struct DamageRequest(double Damage, double ShieldDamageMultiplier, double HullDamageMultiplier,
    double ArmorPenetrationPercent)
{
    public static DamageRequest Neutral(double damage) => new(damage, 1, 1, 0);

    public bool IsValid => double.IsFinite(Damage) && Damage >= 0 &&
        double.IsFinite(ShieldDamageMultiplier) && ShieldDamageMultiplier > 0 &&
        double.IsFinite(HullDamageMultiplier) && HullDamageMultiplier > 0 &&
        double.IsFinite(ArmorPenetrationPercent) && ArmorPenetrationPercent <= 100;

    internal (double ShieldDamage, double RemainingDamage) SplitShield(double available)
    {
        if (available <= 0) return (0, Damage);
        var shieldDamage = Damage * ShieldDamageMultiplier;
        // Repeated recharge steps can leave a rounding residue that prevents shield downtime.
        if (Math.Abs(shieldDamage - available) <= 1e-14 * available) return (available, 0);
        if (shieldDamage <= available) return (shieldDamage, 0);
        return (available, Math.Max(0, Damage - available / ShieldDamageMultiplier));
    }
}
