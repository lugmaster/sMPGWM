namespace sMPGWM.Scripts.AbilitySystem;

public sealed record LaunchProjectileEffect(string Id, string DisplayName, string Description, string ProjectileId, string PresentationId)
    : EffectDefinition(Id, DisplayName, Description);
