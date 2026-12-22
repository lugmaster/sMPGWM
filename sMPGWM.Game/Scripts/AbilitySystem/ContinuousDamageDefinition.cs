using sMPGWM.Scripts.CombatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed record ContinuousDamageDefinition(DamageSourceDefinition DamageSource, double DamagePerSecond, AreaIntensityFalloff Falloff);
