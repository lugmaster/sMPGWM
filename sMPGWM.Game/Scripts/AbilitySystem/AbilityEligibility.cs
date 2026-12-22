using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public static class AbilityEligibility
{
    public static AbilityActivationResult? Rejection(AbilityDefinition ability, TargetingDefinition targeting,
        in AbilityActivationContext context, ConsumableItemDefinition? consumable = null)
    {
        var target = context.Target;
        var caster = context.Caster;
        if (CasterRejection(ability, caster) is { } rejection) return rejection;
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

    internal static AbilityActivationResult? CasterRejection(AbilityDefinition ability, ShipRuntime caster)
    {
        if (!caster.IsAlive) return AbilityActivationResult.CasterIsDead;
        if (caster.IsBlocking) return AbilityActivationResult.Busy;
        if (BlockedByCondition(ability, caster)) return AbilityActivationResult.BlockedByCondition;
        return null;
    }

    internal static bool BlockedByCondition(AbilityDefinition ability, ShipRuntime caster) =>
        caster.IsDisrupted || caster.ShipEffectState.Disables(DisabledCapability.Abilities) ||
        caster.Blocked(ability.BlockedByConditions);

    internal static bool CanPay(ShipRuntime caster, EffectDefinition effect, double energyCost, out double cost)
    {
        cost = effect is CloakEffect && caster.IsCloaked ? 0 : energyCost;
        return cost == 0 || caster.PoweredSystemsAvailable && cost <= caster.Energy.Current;
    }
}
