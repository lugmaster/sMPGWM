using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed record WeaponPresentationDefinition(string Id, int Index) : GameplayDefinition(Id, Id, "", null)
{
    public required string FireSoundPath { get; init; }
    public required string MuzzleScenePath { get; init; }
    public required string MuzzleAnimation { get; init; }
    public string? TracerScenePath { get; init; }
    public int TracerDurationMs { get; init; }
    public string? ProjectileScenePath { get; init; }
    public string? ProjectileAnimation { get; init; }
    public WeaponDeliveryType DeliveryType => ProjectileScenePath == null ? WeaponDeliveryType.HitScan : WeaponDeliveryType.Projectile;
    public required string ImpactScenePath { get; init; }
    public required string ImpactAnimation { get; init; }
    public string? MuzzleShaderPath { get; init; }
    public string? TracerShaderPath { get; init; }
    public string? ImpactShaderPath { get; init; }
    public int MuzzleCapacity { get; init; }
    public int TracerCapacity { get; init; }
    public int ProjectileCapacity { get; init; }
    public int ImpactCapacity { get; init; }
}
