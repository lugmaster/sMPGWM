using System;
using sMPGWM.Scripts.AbilitySystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    internal AbilityActivationResult ApplyAbilityEffect(AbilityExecutionPlan plan, long tick, long instance)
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
                restore.Amount.Value * Stats.HealthCapacity;
            var revision = checked(Revision + 1);
            _healthSystem.Install(Math.Min(Stats.HealthCapacity, Health.Current + amount));
            Revision = revision;
            return AbilityActivationResult.Accepted;
        }
        if (plan.Effect is ReviveEffect revive)
        {
            if (IsAlive || Stats.HealthCapacity <= 0) return AbilityActivationResult.TargetIsNotALivingAlly;
            var revision = checked(Revision + 1);
            var configurationRevision = checked(ConfigurationRevision + 1);
            _conditions.Remove("dead");
            _healthSystem.Install(Math.Min(revive.Health, Stats.HealthCapacity));
            AfterburnerActive = false;
            RefreshPower();
            Revision = revision;
            ConfigurationRevision = configurationRevision;
            return AbilityActivationResult.Accepted;
        }
        return AbilityActivationResult.UnsupportedAbility;
    }
}
