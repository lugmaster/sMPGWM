namespace sMPGWM.Scripts.AbilitySystem;

public sealed record ShieldBlockEffect(string Id, string DisplayName, string Description, double DurationMs, double Reduction)
    : EffectDefinition(Id, DisplayName, Description);
