using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record WeaponPresentationDefinition(string Id, int Index) : GameplayDefinition(Id, Id, "", null)
{
    public required SoundEffectDefinition FireSound { get; init; }
    public required SoundEffectDefinition MetalImpactSound { get; init; }
    public required SoundEffectDefinition ShieldImpactSound { get; init; }
    public required WeaponSpriteDefinition Muzzle { get; init; }
    public WeaponSpriteDefinition? Tracer { get; init; }
    public int TracerDurationMs { get; init; }
    public WeaponSpriteDefinition? Projectile { get; init; }
    public WeaponDeliveryType DeliveryType => Projectile == null ? WeaponDeliveryType.HitScan : WeaponDeliveryType.Projectile;
    public WeaponSpriteDefinition? Impact { get; init; }
    public ExplosionDefinition? ImpactExplosion { get; init; }
    public string? MuzzleShaderPath { get; init; }
    public string? TracerShaderPath { get; init; }
    public string? ProjectileShaderPath { get; init; }
    public string? ImpactShaderPath { get; init; }
    public int MuzzleCapacity { get; init; }
    public int TracerCapacity { get; init; }
    public int ProjectileCapacity { get; init; }
    public int ImpactCapacity { get; init; }
}
