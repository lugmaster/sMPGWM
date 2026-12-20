using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.AbilitySystem;

internal sealed class AbilityTargetPreview
{
    private readonly GameplayCatalogues _data;
    private readonly ConsumableItemDefinition? _consumable;
    private readonly double _energyCost;
    private readonly TargetCategories _affectedTargets;
    private readonly TargetingDefinition? _area;
    private readonly EffectDefinition? _impact;
    private readonly SupportedBehaviour? _behaviour;
    private readonly BehaviourSource _source;
    private readonly EffectSource _sourceId;
    private readonly int _areaEffect;
    private readonly ProjectileDefinition? _projectile;

    internal AbilityExecutionPlan Plan { get; }
    internal bool UsesDestination => Plan.Targeting.Kind == TargetKind.Point || Plan.Effect is TeleportEffect;
    internal float Range { get; }
    internal float Radius { get; }

    internal AbilityTargetPreview(GameplayCatalogues data, AbilityExecutionPlan plan,
        ItemDefinition? provider, double energyCost)
    {
        _data = data;
        Plan = plan;
        _consumable = provider as ConsumableItemDefinition;
        _sourceId = AbilityRuntime.SourceFor(provider);
        _energyCost = energyCost;
        Range = (float)(plan.Effect is TeleportEffect jump ? jump.Range : plan.Targeting.MaxRange ?? 0);
        _affectedTargets = _consumable?.AffectedTargets ?? plan.Definition.AffectedTargets ?? TargetCategories.None;
        if (!plan.Definition.AffectedTargets.HasValue) return;
        switch (FindArea(plan.Effect))
        {
            case DeployOrbEffect orb:
                _areaEffect = data.Effects.GetIndexById(orb.Id) + 1;
                _area = data.Targeting.GetById(orb.TargetingId);
                data.AbilityDefinitions.TryGetBehaviour(orb.BehaviourId, out _behaviour);
                break;
            case CreateAreaEffect cloud:
                _areaEffect = data.Effects.GetIndexById(cloud.Id) + 1;
                _area = data.Targeting.GetById(cloud.TargetingId);
                data.AbilityDefinitions.TryGetBehaviour(cloud.BehaviourId, out _behaviour);
                _source = new(BehaviourSourceKind.Cloud, data.Behaviours.GetIndexById(cloud.BehaviourId) + 1);
                break;
            case SearchAreaEffect search:
                _area = data.Targeting.GetById(search.TargetingId);
                _impact = data.Effects.GetById(search.EffectId);
                break;
            case LaunchProjectileEffect launch:
                _projectile = data.Projectiles.GetById(launch.ProjectileId);
                break;
        }
        Radius = _projectile?.BlastRadius ?? (float)(_area?.Radius ?? 0);
    }

    private EffectDefinition? FindArea(EffectDefinition effect)
    {
        switch (effect)
        {
            case ApplyBehaviourEffect apply:
                var behaviour = _data.Behaviours.GetById(apply.BehaviourId);
                return FromHook(behaviour.OnApplyEffectId) ?? FromHook(behaviour.OnExpireEffectId) ??
                    FromHook(behaviour.OnRemove?.EffectId);
            case SequenceEffect sequence:
                for (var i = 0; i < sequence.EffectIds.Count; i++)
                    if (FromHook(sequence.EffectIds[i]) is { } area) return area;
                break;
            case DeployOrbEffect or CreateAreaEffect or SearchAreaEffect or LaunchProjectileEffect:
                return effect;
        }
        return null;

        EffectDefinition? FromHook(string? id) => id == null ? null : FindArea(_data.Effects.GetById(id));
    }

    internal bool Highlights(ShipController caster, ShipController ship, ShipController? carrier, Vector2 centre, long tick)
    {
        if (ship.IsQueuedForDeletion() || !ship.IsVisibleInTree()) return false;
        var target = ship.ShipRuntime;
        if (!UsesDestination && carrier == null)
            return (!ship.CollisionPolygon.Disabled || !target.IsAlive) && Rejection(caster, ship, centre, tick) == null;
        if (Radius <= 0 || !target.IsVisibleTo(caster.ShipRuntime) ||
            ship != carrier && !_affectedTargets.Allows(caster.ShipRuntime, target)) return false;

        if (_projectile != null)
        {
            if (!target.IsAlive || ship != carrier &&
                !PolygonCollision.OverlapsCircle(ShipPreparation.Get(ship.Definition.Presentation).Collider,
                    ship.ShipPresentation.Visuals.GlobalTransform, centre, Radius)) return false;
            foreach (var entry in _projectile.Abilities)
                if (_data.AbilityDefinitions.TryGetPlan(entry.AbilityId, out var impact) &&
                    AbilityRuntime.Eligible(target, impact.Targeting) &&
                    EffectRejection(impact.Effect, target, tick, 0, impact.Definition) == null)
                    return true;
            return false;
        }
        if (_area == null || ship.DisplayedPosition.DistanceSquaredTo(centre) > Radius * Radius ||
            !AbilityRuntime.Eligible(target, _area)) return false;
        if (_behaviour != null)
        {
            var application = Application(_behaviour, _areaEffect, Plan.Definition, _source);
            return target.BehaviourRejection(_behaviour) == null &&
                (_source.Kind == BehaviourSourceKind.Cloud && !Plan.Definition.StackingPolicy.Independent &&
                 target.ShipEffectState.TryGetCloud(application.StackGroup, 0, out _) ||
                 target.ShipEffectState.CanStack(application, out _, out _));
        }
        return _impact != null && EffectRejection(_impact, target, tick, 0) == null;
    }

    internal static CursorKind Hover(ShipController caster, ShipController? hovered) =>
        hovered == null || hovered == caster ? CursorKind.Default : Crosshair(caster, hovered);

    internal CursorKind CursorFor(ShipController caster, ShipController? hovered, Vector2 point, long tick)
    {
        var target = UsesDestination ? caster : hovered;
        if (target == null) return Crosshair(_consumable?.Targets ?? Plan.Definition.Targets);
        if (Rejection(caster, target, point, tick) != null) return CursorKind.Disabled;
        if (Plan.Effect is TeleportEffect)
            return hovered != null && hovered != caster ? CursorKind.Disabled : CursorKind.LightBlueCrosshair;
        return Plan.Targeting.Kind == TargetKind.Point ? Crosshair(_affectedTargets) : Crosshair(caster, target);
    }

    private static CursorKind Crosshair(ShipController caster, ShipController target) =>
        caster.ShipRuntime.RelationTo(target.ShipRuntime) == ShipRelation.Hostile
            ? CursorKind.RedCrosshair : CursorKind.LightBlueCrosshair;

    private static CursorKind Crosshair(TargetCategories categories) => (categories & TargetCategories.Enemy) != 0
        ? CursorKind.RedCrosshair : CursorKind.LightBlueCrosshair;

    internal AbilityActivationResult? Rejection(ShipController caster, ShipController target, Vector2 point, long tick)
    {
        if (Plan.Effect is TeleportEffect jump)
        {
            if (!point.IsFinite() || caster.GlobalPosition.DistanceSquaredTo(point) > jump.Range * jump.Range)
                return AbilityActivationResult.OutOfRange;
            if (point == caster.GlobalPosition) return AbilityActivationResult.DestinationBlocked;
        }
        var position = Plan.Targeting.Kind == TargetKind.Point ? point : target.GlobalPosition;
        var context = new AbilityActivationContext(caster.ShipRuntime, target.ShipRuntime,
            caster.GlobalPosition.DistanceSquaredTo(position)) { Recipient = target };
        if (AbilityEligibility.Rejection(Plan.Definition, Plan.Targeting, context, _consumable) is { } rejection)
            return rejection;
        if (!AbilityEligibility.CanPay(context.Caster, Plan.Effect, _energyCost, out var cost))
            return AbilityActivationResult.InsufficientEnergy;
        return EffectRejection(Plan.Effect, context.Target, tick, caster == target ? cost : 0);
    }

    private BehaviourInstance Application(SupportedBehaviour behaviour, int effectIndex, AbilityDefinition ability,
        BehaviourSource source = default) => new(behaviour.Definition.Id, 0, 0)
        { SourceId = _sourceId, Ability = ability, EffectIndex = effectIndex, Source = source };

    private AbilityActivationResult? EffectRejection(EffectDefinition effect, ShipRuntime target, long tick,
        double reservedEnergy, AbilityDefinition? ability = null)
    {
        switch (effect)
        {
            case RestoreResourceEffect restore:
                return target.RestoreRejection(restore, tick, out _, reservedEnergy);
            case ApplyBehaviourEffect apply when _data.AbilityDefinitions.TryGetBehaviour(apply.BehaviourId, out var behaviour):
                if (target.BehaviourRejection(behaviour) is { } rejection) return rejection;
                var application = Application(behaviour, _data.Effects.GetIndexById(apply.Id) + 1, ability ?? Plan.Definition);
                return target.ShipEffectState.CanStack(application, out _, out _)
                    ? null : AbilityActivationResult.BehaviourLimit;
            case RemoveBehavioursEffect { AllowEmpty: false } remove when !target.ShipEffectState.CanDispel(remove.Selector):
            case DealDamageEffect when target.IsInvulnerable:
                return AbilityActivationResult.BlockedByCondition;
            case SequenceEffect sequence:
                // Execution accepts a sequence as soon as any of its attempted effects succeeds.
                for (var i = 0; i < sequence.EffectIds.Count; i++)
                {
                    var child = _data.Effects.GetById(sequence.EffectIds[i]);
                    var result = EffectRejection(child, target, tick, reservedEnergy, ability);
                    if (result == null || !sequence.ContinueOnFailure) return result;
                }
                return AbilityActivationResult.BlockedByCondition;
            default:
                return null;
        }
    }
}
