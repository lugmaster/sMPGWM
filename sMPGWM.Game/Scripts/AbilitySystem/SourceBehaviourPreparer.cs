using System;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal static class SourceBehaviourPreparer
{
    internal static SupportedBehaviour Prepare(BehaviourDefinition definition)
    {
        if (definition.ContinuousDamage is not { } damage ||
            !double.IsFinite(damage.DamagePerSecond) || damage.DamagePerSecond < 0 || !Enum.IsDefined(damage.Falloff) ||
            definition.Lifetime.Kind != BehaviourLifetimeKind.UntilRemoved || definition.Lifetime.DurationMs != null ||
            definition.Stacking.Scope != StackingScope.PerTargetDefinitionSource || definition.Stacking.Policy != StackingPolicy.Discard ||
            definition.OrdinaryRemoval || definition.Modifiers.Count != 0 || definition.GrantedConditions.Count != 0 ||
            definition.GrantedConditionsAfterFirstTick.Count != 0 || definition.DisabledCapabilities.Count != 0 ||
            definition.Interrupts.Count != 0 || definition.OnApplyEffectId != null || definition.OnExpireEffectId != null ||
            definition.OnRemove != null || definition.LethalProtection != null || definition.PeriodicAccumulator != null ||
            definition.BlockedPolicy is not (null or BlockedBehaviourPolicy.Remove))
            throw new ArgumentException($"Behaviour '{definition.Id}': continuous damage requires a source-bound, until-removed, non-dispellable behaviour without additional contributions or hooks.");
        return new(definition, 0, 0, 0) { Modifiers = Array.Empty<StatModifier>() };
    }
}
