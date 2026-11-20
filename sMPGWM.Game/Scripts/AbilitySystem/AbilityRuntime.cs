using System;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
namespace sMPGWM.Scripts.AbilitySystem;
public sealed class AbilityRuntime : IDisposable
{
    private long _nextInstance;
    private bool _disposed;
    public bool IsOnCooldown(ShipRuntime caster, string abilityId, long tick) =>
        caster.IsAbilityOnCooldown(abilityId, tick);
    public GameplayCatalogues GameplayCatalogues { get; }

    public AbilityRuntime(GameplayCatalogues definitions) { GameplayCatalogues = definitions; }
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
        if (!context.Caster.AbilityAdmissionAvailable) return AbilityActivationResult.AbilityNotGranted;
        if (!GameplayCatalogues.AbilityDefinitions.TryGetPlan(abilityId, out var plan))
            return GameplayCatalogues.AbilityDefinitions.TryGetById(abilityId, out _) ? AbilityActivationResult.UnsupportedAbility : AbilityActivationResult.AbilityNotGranted;
        if (!sourceValidated && !AbilityAdmissionSystem.Allows(plan.Definition, context.Caster.AbilityGrants))
            return AbilityActivationResult.AbilityNotGranted;
        if (AbilityEligibility.Rejection(plan.Definition, plan.Targeting, context) is { } rejection) return rejection;
        if (IsOnCooldown(context.Caster, abilityId, tick)) return AbilityActivationResult.OnCooldown;
        try
        {
            if (tick < 0) return AbilityActivationResult.InvalidGameplayValues;
            var deadline = checked(tick + SimulationTiming.MillisecondsToTicks(plan.Definition.CooldownMs));
            if (plan.Definition.CooldownMs > 0)
            {
                _ = checked(context.Caster.Revision + 2);
                context.Caster.ValidateAbilityCooldown(abilityId, deadline);
            }
            // Reserve identity before publishing state changes; observers may activate another ability.
            var instance = checked(++_nextInstance);
            var result = context.Target.ApplyAbilityEffect(plan, tick, instance);
            if (result != AbilityActivationResult.Accepted) return result;
            if (plan.Definition.CooldownMs > 0) context.Caster.StartAbilityCooldown(abilityId, deadline);
        }
        catch (Exception error) when (error is OverflowException or InvalidOperationException or ArgumentOutOfRangeException)
        { return AbilityActivationResult.InvalidGameplayValues; }
        // Observer failures must escape after commit, never masquerade as a rejected activation.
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
