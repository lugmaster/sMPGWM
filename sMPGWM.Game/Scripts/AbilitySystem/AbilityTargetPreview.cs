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

    internal static CursorKind Hover(ShipController caster, ShipController? hovered) =>
        hovered == null || hovered == caster ? CursorKind.Default : Crosshair(caster, hovered);

    internal CursorKind CursorFor(ShipController caster, ShipController? hovered, Vector2 point, long tick)
    {
        if (plan.Effect is TeleportEffect jump)
            return caster.GlobalPosition.DistanceSquaredTo(point) > jump.Range * jump.Range ||
                point == caster.GlobalPosition || hovered != null && hovered != caster
                ? CursorKind.Disabled : CursorKind.LightBlueCrosshair;
        if (plan.Targeting.Kind == TargetKind.Point)
        {
            if (caster.GlobalPosition.DistanceSquaredTo(point) > plan.Targeting.MaxRange * plan.Targeting.MaxRange)
                return CursorKind.Disabled;
            return Crosshair(plan.Definition.AffectedTargets!.Value);
        }
        if (hovered == null) return Crosshair(consumable?.Targets ?? plan.Definition.Targets);
        return ShipRejection(caster, hovered, tick) == null ? Crosshair(caster, hovered) : CursorKind.Disabled;
    }

    private static CursorKind Crosshair(ShipController caster, ShipController target) =>
        caster.ShipRuntime.RelationTo(target.ShipRuntime) == ShipRelation.Hostile
            ? CursorKind.RedCrosshair : CursorKind.LightBlueCrosshair;

    private static CursorKind Crosshair(TargetCategories categories) => (categories & TargetCategories.Enemy) != 0
        ? CursorKind.RedCrosshair : CursorKind.LightBlueCrosshair;

    internal AbilityActivationResult? ShipRejection(ShipController caster, ShipController target, long tick)
    {
        var context = new AbilityActivationContext(caster.ShipRuntime, target.ShipRuntime,
            caster.GlobalPosition.DistanceSquaredTo(target.GlobalPosition)) { Recipient = target };
        if (AbilityEligibility.Rejection(plan.Definition, plan.Targeting, context, consumable) is { } rejection)
            return rejection;
        if (energyCost > 0 && (!context.Caster.PoweredSystemsAvailable || energyCost > context.Caster.Energy.Current))
            return AbilityActivationResult.InsufficientEnergy;
        return EffectRejection(plan.Effect, context.Target, tick, caster == target ? energyCost : 0);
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
