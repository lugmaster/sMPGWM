using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record WeaponItemDefinition(string id, string displayName, string categoryName, string description,
    bool canStack, int stackLimit, IconDefinition icon)
    : ItemDefinition(id, displayName, categoryName, description, canStack, stackLimit, icon)
{
    public required string Archetype { get; init; }
    public double SetBonusPercent { get; init; }
    public bool CanPairWith(WeaponItemDefinition other) =>
        CategoryId is "light_weapon" or "medium_weapon" && other.CategoryId is "light_weapon" or "medium_weapon" &&
        Archetype == other.Archetype;

    public required WeaponDeliveryType DeliveryType { get; init; }
    public required TargetCategories Targets { get; init; }
    public TargetCategories AffectedTargets { get; init; }
    public ProjectileDefinition? Projectile { get; init; }
    public required WeaponPresentationDefinition Presentation { get; init; }
    public TurretPresentationDefinition? TurretPresentation { get; init; }
    public required string DamageSource { get; init; }
    public required bool AllowArmorPenetrationModifiers { get; init; }
    public double ArmorPenetrationPercent { get; init; }
    public double ShieldDamageMultiplier { get; init; } = 1;
    public double HullDamageMultiplier { get; init; } = 1;
    public required double Damage { get; init; }
    public required double AttackSpeed { get; init; }
    public required double Range { get; init; }
    public required double EnergyConsumption { get; init; }
    public required WeaponSupplyDefinition Supply { get; init; }
    public double SpreadDegrees { get; init; }
}
