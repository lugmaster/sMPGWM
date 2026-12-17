using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    internal AbilityActivationResult CommitAbility(ShipRuntime target, AbilityExecutionPlan plan,
        long tick, long instance, double cost, long cooldown, long deadline)
    {
        if (_committing) return AbilityActivationResult.Busy;
        _ = checked(Revision + 6);
        _ = checked(ConfigurationRevision + 3);
        if (cost > 0) ValidateReloadCancellation();
        var effect = plan.Effect;
        if (IsCloaked && effect is not CloakEffect && cooldown > 0 && _abilityCooldowns.Count >= MaxAbilityCooldowns - 1)
            return AbilityActivationResult.Busy;
        _committing = true;
        try
        {
            if (effect is not (CloakEffect or ShieldBlockEffect or TeleportEffect))
            {
                var result = target.ApplyAbilityEffect(plan, tick, instance);
                if (result != AbilityActivationResult.Accepted) return result;
            }
            if (IsCloaked)
            {
                Decloak(tick);
                if (effect is CloakEffect) return AbilityActivationResult.Accepted;
            }
            if (cost > 0)
            {
                var couldMove = MovementAvailable;
                _energySystem.Spend(cost);
                RefreshPower();
                if (couldMove != MovementAvailable) ConfigurationRevision++;
                Revision++;
            }
            if (effect is CloakEffect cloak)
            {
                StartCloak(plan.Definition.Id, tick, cloak.EnergyPerSec, cooldown);
            }
            else
            {
                if (effect is ShieldBlockEffect block)
                    StartShieldBlock(tick, SimulationTiming.MillisecondsToTicks(block.DurationMs), block.Reduction);
                if (cooldown > 0) StartAbilityCooldown(plan.Definition.Id, deadline);
            }
            return AbilityActivationResult.Accepted;
        }
        finally { _committing = false; }
    }

    private AbilityActivationResult ApplyAbilityEffect(AbilityExecutionPlan plan, long tick, long instance)
    {
        if (plan.Behaviour is { } behaviour)
        {
            foreach (var blocked in behaviour.Definition.BlockedByConditions)
                if (_conditions.Contains(blocked)) return AbilityActivationResult.BlockedByCondition;
            return ApplyBehaviour(behaviour, tick, instance, out _)
                ? AbilityActivationResult.Accepted : AbilityActivationResult.BehaviourLimit;
        }
        if (plan.Effect is RestoreResourceEffect restore)
        {
            foreach (var blocked in restore.BlockedByConditions)
                if (_conditions.Contains(blocked)) return AbilityActivationResult.BlockedByCondition;
            var amount = restore.Amount.Kind == ResourceAmountKind.Flat ? restore.Amount.Value :
                restore.Amount.Value * ResolvedShipStats.HealthCapacity;
            var revision = checked(Revision + 1);
            _healthSystem.Install(Math.Min(ResolvedShipStats.HealthCapacity, Health.Current + amount));
            Revision = revision;
            return AbilityActivationResult.Accepted;
        }
        if (plan.Effect is ReviveEffect revive)
        {
            if (IsAlive || ResolvedShipStats.HealthCapacity <= 0) return AbilityActivationResult.TargetIsNotALivingAlly;
            var revision = checked(Revision + 1);
            var configurationRevision = checked(ConfigurationRevision + 1);
            _conditions.Remove("dead");
            _healthSystem.Install(Math.Min(revive.Health, ResolvedShipStats.HealthCapacity));
            AfterburnerActive = false;
            RefreshPower();
            Revision = revision;
            ConfigurationRevision = configurationRevision;
            return AbilityActivationResult.Accepted;
        }
        return AbilityActivationResult.UnsupportedAbility;
    }
}
