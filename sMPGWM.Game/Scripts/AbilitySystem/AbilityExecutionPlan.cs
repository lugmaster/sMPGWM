namespace sMPGWM.Scripts.AbilitySystem;

internal sealed record AbilityExecutionPlan(AbilityDefinition Definition, TargetingDefinition Targeting,
    SupportedBehaviour? Behaviour, EffectDefinition Effect);
