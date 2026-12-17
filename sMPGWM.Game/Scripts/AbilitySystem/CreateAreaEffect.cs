namespace sMPGWM.Scripts.AbilitySystem;

public sealed record CreateAreaEffect(string Id, string DisplayName, string Description, string TargetingId,
    string BehaviourId, double DurationMs) : EffectDefinition(Id, DisplayName, Description);
