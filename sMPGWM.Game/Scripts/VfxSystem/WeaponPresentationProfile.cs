using sMPGWM.Scripts.AudioSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class WeaponPresentationProfile
{
    internal WeaponPresentationDefinition Definition { get; }
    internal float FireGainDb { get; }
    internal float ImpactGainDb { get; }
    public string Id => Definition.Id;
    public PreparedWeaponSprite Muzzle { get; }
    public PreparedWeaponSprite? Tracer { get; }
    public PreparedWeaponSprite? Projectile { get; }
    public PreparedWeaponSprite? Impact { get; }
    public ExplosionDefinition? ImpactExplosion => Definition.ImpactExplosion;
    public PreparedSoundEffect FireSound { get; }
    public PreparedSoundEffect MetalImpactSound { get; }
    public PreparedSoundEffect ShieldImpactSound { get; }
    public double MuzzleDuration => Muzzle.Duration;
    public double TracerDuration => Definition.TracerDurationMs / 1000d;
    public double ImpactDuration => ImpactExplosion is { } explosion
        ? explosion.FrameCount / explosion.FramesPerSecond : Impact!.Duration;

    internal WeaponPresentationProfile(WeaponPresentationDefinition definition, PreparedWeaponSprite muzzle,
        PreparedWeaponSprite? tracer, PreparedWeaponSprite? projectile, PreparedWeaponSprite? impact,
        PreparedSoundEffect fireSound, PreparedSoundEffect metalImpactSound, PreparedSoundEffect shieldImpactSound)
    {
        Definition = definition;
        (FireGainDb, ImpactGainDb) = AudioSettings.GetWeaponGainsDb(definition.Id);
        Muzzle = muzzle;
        Tracer = tracer;
        Projectile = projectile;
        Impact = impact;
        FireSound = fireSound;
        MetalImpactSound = metalImpactSound;
        ShieldImpactSound = shieldImpactSound;
    }
}
