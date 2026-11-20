namespace sMPGWM.Scripts.WeaponSystem;

public readonly record struct EffectiveWeaponValues(double Damage, double AttackSpeed, int MagazineCapacity,
    long ReloadDurationTicks, double SustainedDps);
