using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public static class AbilityEligibility
{
    public static AbilityActivationResult? Rejection(AbilityDefinition ability, TargetingDefinition targeting,
        in AbilityActivationContext context, ConsumableItemDefinition? consumable = null)
    {
        if (CasterRejected(ability, context, out var abilityActivationResult)) return abilityActivationResult;
        var target = context.Target;
        var caster = context.Caster;
        var validRelation = consumable != null
            ? !consumable.TargetsSelfOnly || target == caster
            : targeting.Relation switch
            {
                TargetRelation.Self or TargetRelation.Point => target == caster,
                TargetRelation.SelfOrAlly => target.IsAllyOf(caster),
                TargetRelation.AllyOther => target != caster && target.IsAllyOf(caster),
                TargetRelation.Hostile => !target.IsAllyOf(caster),
                _ => false
            };
        if (!validRelation || targeting.MechanicalOnly && !target.Mechanical || !target.AbilityAdmissionAvailable ||
            !target.IsVisibleTo(caster) || (targeting.LifeState == TargetLifeState.Alive
                ? !target.IsAlive : target.IsAlive || target.Health.Capacity <= 0))
        {
            if (consumable != null) return AbilityActivationResult.InvalidTarget;
            return targeting.Relation == TargetRelation.Hostile
                ? AbilityActivationResult.TargetIsNotALivingHostile
                : AbilityActivationResult.TargetIsNotALivingAlly;
        }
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

        if (context.Caster.ShipEffectState.Disables(DisabledCapability.Abilities))
        {
            abilityActivationResult = AbilityActivationResult.BlockedByCondition;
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
