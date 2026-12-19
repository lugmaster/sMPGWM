using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record EnemyWeaponDefinition(WeaponDeliveryType DeliveryType, EnemyWeaponSupplyMode SupplyMode,
    WeaponPresentationDefinition Presentation, string DamageSource, double Damage, double AttackSpeed, double Range,
    double SpreadDegrees, int AmmoCapacity = 0, double ReloadDuration = 0)
{
    public required TargetCategories Targets { get; init; }
    public TargetCategories AffectedTargets { get; init; }
    public ProjectileDefinition? Projectile { get; init; }
    public double EnergyPerShot { get; init; }
    public double ArmorPenetrationPercent { get; init; }
    public double ShieldDamageMultiplier { get; init; } = 1;
    public double HullDamageMultiplier { get; init; } = 1;
}
