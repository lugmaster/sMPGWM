using sMPGWM.Scripts.CombatSystem;

namespace sMPGWM.Scripts.WeaponSystem;

public readonly record struct EffectiveWeaponValues(DamageRequest DamageRequest, double AttackSpeed, int MagazineCapacity,
    long ReloadDurationTicks, double SustainedDps)
{
    public double Damage => DamageRequest.Damage;
    public double ShieldDamageMultiplier => DamageRequest.ShieldDamageMultiplier;
    public double HullDamageMultiplier => DamageRequest.HullDamageMultiplier;
    public double ArmorPenetrationPercent => DamageRequest.ArmorPenetrationPercent;
}
