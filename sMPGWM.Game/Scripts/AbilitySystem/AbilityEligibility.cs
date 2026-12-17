using System;

namespace sMPGWM.Scripts.AbilitySystem;

public static class AbilityEligibility
{
    public static AbilityActivationResult? Rejection(AbilityDefinition ability, TargetingDefinition targeting,
        in AbilityActivationContext context)
    {
        if (CasterRejected(ability, context, out var abilityActivationResult)) return abilityActivationResult;
        if (!context.Target.AbilityAdmissionAvailable || !context.Target.IsVisibleTo(context.Caster) ||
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

    internal static bool CasterRejected(AbilityDefinition ability, AbilityActivationContext context,
        out AbilityActivationResult? abilityActivationResult)
    {
        if (!context.Caster.IsAlive)
        {
            abilityActivationResult = AbilityActivationResult.CasterIsDead;
            return true;
        }

        var conditions = context.Caster.Conditions;
        for (var index = 0; index < conditions.Count; index++)
        {
            var condition = conditions[index];
            if (condition == "disrupted")
            {
                abilityActivationResult = AbilityActivationResult.BlockedByCondition;
                return true;
            }

            for (var blocked = 0; blocked < ability.BlockedByConditions.Count; blocked++)
                if (condition == ability.BlockedByConditions[blocked])
                {
                    abilityActivationResult = AbilityActivationResult.BlockedByCondition;
                    return true;
                }
        }

        abilityActivationResult = null;
        return false;
    }
}
