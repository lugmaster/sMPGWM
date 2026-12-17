using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public static class AbilityEligibility
{
    public static AbilityActivationResult? Rejection(AbilityDefinition ability, TargetingDefinition targeting,
        in AbilityActivationContext context, ConsumableItemDefinition? consumable = null)
    {
        if (CasterRejected(ability, context, out var abilityActivationResult)) return abilityActivationResult;
        var target = context.Target;
        var caster = context.Caster;
        var targets = consumable?.Targets ?? ability.Targets;
        var validRelation = targeting.Kind == TargetKind.Point ? target == caster : targets.Allows(caster, target);
        if (!validRelation || targeting.MechanicalOnly && !target.Mechanical || !target.AbilityAdmissionAvailable ||
            !target.IsVisibleTo(caster) || (targeting.LifeState == TargetLifeState.Alive
                ? !target.IsAlive : target.IsAlive || target.Health.Capacity <= 0 ||
                    context.Recipient?.ControllingPlayer?.RespawnRequested == true))
            return InvalidTarget(targets, consumable != null);
        if (!double.IsFinite(context.DistanceSquared) || context.DistanceSquared < 0 ||
            targeting.MaxRange is { } range && context.DistanceSquared > range * range)
            return AbilityActivationResult.OutOfRange;
        return null;
    }

    internal static AbilityActivationResult InvalidTarget(TargetCategories targets, bool consumable) =>
        consumable ? AbilityActivationResult.InvalidTarget : targets switch
        {
            TargetCategories.Enemy => AbilityActivationResult.TargetIsNotALivingHostile,
            TargetCategories.Self or TargetCategories.Allied or (TargetCategories.Self | TargetCategories.Allied)
                => AbilityActivationResult.TargetIsNotALivingAlly,
            _ => AbilityActivationResult.InvalidTarget
        };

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
