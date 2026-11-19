using System;

namespace sMPGWM.Scripts.AbilitySystem;

public static class AbilityEligibility
{
    public static AbilityActivationResult? Rejection(AbilityDefinition ability, TargetingDefinition targeting,
        in AbilityActivationContext context)
    {
        if (!context.Caster.IsAlive) return AbilityActivationResult.CasterIsDead;
        foreach (var condition in context.Caster.Conditions)
        {
            if (condition == "disrupted") return AbilityActivationResult.BlockedByCondition;
            foreach (var blocked in ability.BlockedByConditions)
                if (condition == blocked) return AbilityActivationResult.BlockedByCondition;
        }
        if (!context.Target.AbilityAdmissionAvailable ||
            (targeting.LifeState == TargetLifeState.Alive ? !context.Target.IsAlive : context.Target.IsAlive || context.Target.Health.Capacity <= 0) ||
            (targeting.Relation == TargetRelation.Hostile
                ? context.Target == context.Caster || context.Target.IsAllyOf(context.Caster)
                : !context.Target.IsAllyOf(context.Caster)) ||
            targeting.Relation == TargetRelation.Self && context.Target != context.Caster ||
            targeting.Relation == TargetRelation.AllyOther && context.Target == context.Caster)
            return targeting.Relation == TargetRelation.Hostile
                ? AbilityActivationResult.TargetIsNotALivingHostile
                : AbilityActivationResult.TargetIsNotALivingAlly;
        if (!double.IsFinite(context.DistanceSquared) || context.DistanceSquared < 0 ||
            targeting.MaxRange is { } range && context.DistanceSquared > range * range)
            return AbilityActivationResult.OutOfRange;
        return null;
    }
}
