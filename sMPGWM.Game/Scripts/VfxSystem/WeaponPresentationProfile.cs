using Godot;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class WeaponPresentationProfile
{
    internal WeaponPresentationDefinition Definition { get; }
    public string Id => Definition.Id;
    public PreparedWeaponSprite Muzzle { get; }
    public PreparedWeaponSprite? Tracer { get; }
    public PreparedWeaponSprite? Projectile { get; }
    public PreparedWeaponSprite? Impact { get; }
    public ExplosionDefinition? ImpactExplosion => Definition.ImpactExplosion;
    public AudioStream Audio { get; }
    public double MuzzleDuration => Muzzle.Duration;
    public double TracerDuration => Definition.TracerDurationMs / 1000d;
    public double ImpactDuration => ImpactExplosion is { } explosion
        ? explosion.FrameCount / explosion.FramesPerSecond : Impact!.Duration;

    internal WeaponPresentationProfile(WeaponPresentationDefinition definition, PreparedWeaponSprite muzzle,
        PreparedWeaponSprite? tracer, PreparedWeaponSprite? projectile, PreparedWeaponSprite? impact, AudioStream audio)
    {
        Definition = definition;
        Muzzle = muzzle;
        Tracer = tracer;
        Projectile = projectile;
        Impact = impact;
        Audio = audio;
    }
}
