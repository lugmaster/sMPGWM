using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.AbilitySystem;

internal sealed class AbilityTargetPreview(GameplayCatalogues data, AbilityExecutionPlan plan,
    ConsumableItemDefinition? consumable, double energyCost)
{
    internal AbilityExecutionPlan Plan => plan;
    internal bool UsesDestination => plan.Targeting.Kind == TargetKind.Point || plan.Effect is TeleportEffect;

    internal static CursorKind Hover(ShipController caster, ShipController? hovered) =>
        hovered == null || hovered == caster ? CursorKind.Default : Crosshair(caster, hovered);

    internal CursorKind CursorFor(ShipController caster, ShipController? hovered, Vector2 point, long tick)
    {
        var target = UsesDestination ? caster : hovered;
        if (target == null) return Crosshair(consumable?.Targets ?? plan.Definition.Targets);
        if (Rejection(caster, target, point, tick) != null) return CursorKind.Disabled;
        if (plan.Effect is TeleportEffect)
            return hovered != null && hovered != caster ? CursorKind.Disabled : CursorKind.LightBlueCrosshair;
        return plan.Targeting.Kind == TargetKind.Point
            ? Crosshair(plan.Definition.AffectedTargets!.Value) : Crosshair(caster, target);
    }

    private static CursorKind Crosshair(ShipController caster, ShipController target) =>
        caster.ShipRuntime.RelationTo(target.ShipRuntime) == ShipRelation.Hostile
            ? CursorKind.RedCrosshair : CursorKind.LightBlueCrosshair;

    private static CursorKind Crosshair(TargetCategories categories) => (categories & TargetCategories.Enemy) != 0
        ? CursorKind.RedCrosshair : CursorKind.LightBlueCrosshair;

    internal AbilityActivationResult? Rejection(ShipController caster, ShipController target, Vector2 point, long tick)
    {
        if (plan.Effect is TeleportEffect jump)
        {
            if (!point.IsFinite() || caster.GlobalPosition.DistanceSquaredTo(point) > jump.Range * jump.Range)
                return AbilityActivationResult.OutOfRange;
            if (point == caster.GlobalPosition) return AbilityActivationResult.DestinationBlocked;
        }
        var position = plan.Targeting.Kind == TargetKind.Point ? point : target.GlobalPosition;
        var context = new AbilityActivationContext(caster.ShipRuntime, target.ShipRuntime,
            caster.GlobalPosition.DistanceSquaredTo(position)) { Recipient = target };
        if (AbilityEligibility.Rejection(plan.Definition, plan.Targeting, context, consumable) is { } rejection)
            return rejection;
        if (!AbilityEligibility.CanPay(context.Caster, plan.Effect, energyCost, out var cost))
            return AbilityActivationResult.InsufficientEnergy;
        return EffectRejection(plan.Effect, context.Target, tick, caster == target ? cost : 0);
    }

    private AbilityActivationResult? EffectRejection(EffectDefinition effect, ShipRuntime target, long tick, double reservedEnergy)
    {
        switch (effect)
        {
            case RestoreResourceEffect restore:
                return target.RestoreRejection(restore, tick, out _, reservedEnergy);
            case ApplyBehaviourEffect apply when data.AbilityDefinitions.TryGetBehaviour(apply.BehaviourId, out var behaviour):
                if (target.BehaviourRejection(behaviour) is { } rejection) return rejection;
                return target.ShipEffectState.CanStack(behaviour.Definition, default, out _, out _)
                    ? null : AbilityActivationResult.BehaviourLimit;
            case RemoveBehavioursEffect remove when !target.ShipEffectState.CanDispel(remove.Selector):
            case DealDamageEffect when target.IsInvulnerable:
                return AbilityActivationResult.BlockedByCondition;
            case SequenceEffect sequence:
                // Execution accepts a sequence as soon as any of its attempted effects succeeds.
                for (var i = 0; i < sequence.EffectIds.Count; i++)
                {
                    var child = data.Effects.GetById(sequence.EffectIds[i]);
                    var result = EffectRejection(child, target, tick, reservedEnergy);
                    if (result == null || !sequence.ContinueOnFailure) return result;
                }
                return AbilityActivationResult.BlockedByCondition;
            default:
                return null;
        }
    }
}
