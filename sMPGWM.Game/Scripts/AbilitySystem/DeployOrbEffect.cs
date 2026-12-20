namespace sMPGWM.Scripts.AbilitySystem;

public sealed record DeployOrbEffect(string Id, string DisplayName, string Description, string TargetingId,
    string BehaviourId, double DurationMs, double Speed) : EffectDefinition(Id, DisplayName, Description);
