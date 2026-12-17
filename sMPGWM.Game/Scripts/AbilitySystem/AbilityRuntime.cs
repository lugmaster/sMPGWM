using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
namespace sMPGWM.Scripts.AbilitySystem;
public sealed class AbilityRuntime : IDisposable
{
    private long _nextInstance;
    private bool _disposed;
    private readonly Dictionary<string, SupportedBehaviour> _sourceBehaviours = new(StringComparer.Ordinal);
    public bool IsOnCooldown(ShipRuntime caster, string abilityId, long tick) =>
        caster.IsAbilityOnCooldown(abilityId, tick);
    public GameplayCatalogues GameplayCatalogues { get; }

    public AbilityRuntime(GameplayCatalogues definitions)
    {
        GameplayCatalogues = definitions;
        foreach (var behaviour in definitions.Behaviours.All)
            if (behaviour.ContinuousDamage != null) _sourceBehaviours.Add(behaviour.Id, SourceBehaviourPreparer.Prepare(behaviour));
    }
    public AbilityActivationResult ApplySourceBehaviour(ShipRuntime target, string behaviourId, BehaviourSource source, long tick)
    {
        if (_disposed) return AbilityActivationResult.SessionEnded;
        if (!source.IsValid || source.Kind == BehaviourSourceKind.None || tick < 0)
            return AbilityActivationResult.InvalidGameplayValues;
        if (!_sourceBehaviours.TryGetValue(behaviourId, out var behaviour)) return AbilityActivationResult.UnsupportedAbility;
        if (!target.IsAlive) return AbilityActivationResult.TargetIsNotALivingAlly;
        foreach (var blocked in behaviour.Definition.BlockedByConditions)
            foreach (var condition in target.Conditions)
                if (blocked == condition) return AbilityActivationResult.BlockedByCondition;
        if (target.ShipEffectState.Contains(behaviourId, source)) return AbilityActivationResult.Accepted;
        var identity = checked(++_nextInstance);
        if (!target.ApplyBehaviour(behaviour, tick, identity, out _, source)) return AbilityActivationResult.BehaviourLimit;
        target.PublishChanges();
        return AbilityActivationResult.Accepted;
    }
    public bool RemoveSourceBehaviour(ShipRuntime target, string behaviourId, BehaviourSource source)
    {
        if (_disposed || !source.IsValid || source.Kind == BehaviourSourceKind.None) return false;
        return target.RemoveSourceBehaviour(behaviourId, source);
    }
    public bool AdvanceSourceBehaviour(ShipRuntime target, string behaviourId, BehaviourSource source, double intensity, SimulationStep step)
    {
        if (!double.IsFinite(intensity) || intensity < 0 || intensity > 1) throw new ArgumentOutOfRangeException(nameof(intensity));
        if (_disposed || !source.IsValid || source.Kind == BehaviourSourceKind.None || !target.IsAlive) return false;
        if (step.Tick < target.AuthoritativeTick) throw new ArgumentOutOfRangeException(nameof(step));
        if (!target.ShipEffectState.TryContinuousDamage(behaviourId, source, step.Tick, out var damage)) return false;
        target.ResolveDamage(damage.DamagePerSecond * intensity * step.DeltaSeconds);
        return true;
    }
    public long CaptureSequence() => _nextInstance;
    public void RestoreSequence(long sequence)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (sequence < _nextInstance || sequence == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(sequence));
        _nextInstance = sequence;
    }
    public AbilityActivationResult Activate(string abilityId, in AbilityActivationContext context, long tick)
        => Activate(abilityId, context, tick, false);

    internal AbilityActivationResult Activate(string abilityId, in AbilityActivationContext context, long tick,
        bool sourceValidated, Action? commitSource = null)
    {
        if (_disposed) return AbilityActivationResult.SessionEnded;
        if (!context.Caster.AbilityAdmissionAvailable || context.Caster.DockingControlsLocked) return AbilityActivationResult.AbilityNotGranted;
        if (!GameplayCatalogues.AbilityDefinitions.TryGetPlan(abilityId, out var plan))
            return GameplayCatalogues.AbilityDefinitions.TryGetById(abilityId, out _) ? AbilityActivationResult.UnsupportedAbility : AbilityActivationResult.AbilityNotGranted;
        var enemyAbility = default(EnemyAbility);
        if (context.Caster.Enemy is { } enemy)
        {
            if (!enemy.TryGetAbility(abilityId, out enemyAbility)) return AbilityActivationResult.AbilityNotGranted;
        }
        else
        {
            if (!sourceValidated && !AbilityAdmissionSystem.Allows(plan.Definition, context.Caster.AbilityGrants))
                return AbilityActivationResult.AbilityNotGranted;
        }
        if (AbilityEligibility.Rejection(plan.Definition, plan.Targeting, context) is { } rejection) return rejection;
        if (IsOnCooldown(context.Caster, abilityId, tick)) return AbilityActivationResult.OnCooldown;
        try
        {
            if (tick < 0 || (plan.Effect is CloakEffect or ShieldBlockEffect or TeleportEffect && tick < context.Caster.AuthoritativeTick))
                return AbilityActivationResult.InvalidGameplayValues;
            if (plan.Effect is ShieldBlockEffect timedBlock)
                _ = checked(tick + SimulationTiming.MillisecondsToTicks(timedBlock.DurationMs));
            var cooldown = context.Caster.IsEnemy ? enemyAbility.CooldownTicks : SimulationTiming.MillisecondsToTicks(plan.Definition.CooldownMs);
            var deadline = checked(tick + cooldown);
            var cost = 0d;
            if (!context.Caster.IsEnemy && !(plan.Effect is CloakEffect && context.Caster.IsCloaked))
            {
                for (var i = 0; i < plan.Definition.Costs.Count; i++) cost += plan.Definition.Costs[i].Amount;
                if (cost > 0 && (!context.Caster.PoweredSystemsAvailable || cost > context.Caster.Energy.Current))
                    return AbilityActivationResult.InsufficientEnergy;
            }
            if (plan.Effect is ShieldBlockEffect && !context.Caster.ShieldProtectionAvailable)
                return AbilityActivationResult.ShieldUnavailable;
            if (plan.Effect is TeleportEffect && context.TeleportShip == null)
                return AbilityActivationResult.DestinationBlocked;
            if (cooldown > 0)
            {
                _ = checked(context.Caster.Revision + 2);
                context.Caster.ValidateAbilityCooldown(abilityId, deadline);
            }
            // Reserve identity before publishing state changes; observers may activate another ability.
            var instance = checked(++_nextInstance);
            var result = context.Caster.CommitAbility(context.Target, plan, tick, instance, cost, cooldown, deadline);
            if (result != AbilityActivationResult.Accepted) return result;
        }
        catch (Exception error) when (error is OverflowException or InvalidOperationException or ArgumentOutOfRangeException)
        { return AbilityActivationResult.InvalidGameplayValues; }
        // Observer failures must escape after commit, never masquerade as a rejected activation.
        if (plan.Effect is TeleportEffect && context.TeleportShip is { } ship)
        {
            ship.Teleport(context.Destination, ship.GlobalRotation, ship.Velocity);
            ship.ForceUpdateTransform();
        }
        commitSource?.Invoke();
        context.Target.PublishChanges();
        if (!ReferenceEquals(context.Target, context.Caster)) context.Caster.PublishChanges();
        return AbilityActivationResult.Accepted;
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
