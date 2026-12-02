namespace sMPGWM.Scripts.AbilitySystem;

public sealed record ContinuousDamageDefinition(string DamageSourceId, double DamagePerSecond, AreaIntensityFalloff Falloff);
