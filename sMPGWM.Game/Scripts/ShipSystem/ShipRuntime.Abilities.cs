using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    internal AbilityActivationResult CommitAbility(AbilityRuntime runtime, in AbilityActivationContext context, AbilityExecutionPlan plan,
        long tick, long instance, double cost, long cooldown, long deadline, long owner, ItemSystem.ItemEntity? equipment,
        TargetCategories affectedTargets, EffectSource sourceId)
    {
        if (_committing || context.Target._committing) return AbilityActivationResult.Busy;
        _ = checked(Revision + 6);
        _ = checked(ConfigurationRevision + 3);
        if (cost > 0) ValidateReloadCancellation();
        var effect = plan.Effect;
        if (IsCloaked && effect is not CloakEffect && cooldown > 0 && _abilityCooldowns.Count >= MaxAbilityCooldowns - 1)
            return AbilityActivationResult.Busy;
        var energy = _energySystem.Current;
        var depleted = EnergyDepleted;
        var couldMove = MovementAvailable;
        var accepted = false;
        _committing = context.Target._committing = true;
        try
        {
            // Reserve the cost first so a self-restore sees the energy already spent.
            if (cost > 0) _energySystem.Spend(cost);
            if (effect is not (CloakEffect or ShieldBlockEffect or TeleportEffect or LaunchProjectileEffect or CreateAreaEffect or DeployOrbEffect))
            {
                var result = runtime.Execute(context.Target, effect, tick, instance, context.Origin?.EntityId,
                    FactionId, affectedTargets, sourceId, plan.Definition);
                if (result != AbilityActivationResult.Accepted) return result;
            }
            accepted = true;
            if (IsCloaked)
            {
                Decloak(tick);
                if (effect is CloakEffect) return AbilityActivationResult.Accepted;
            }
            if (cost > 0)
            {
                RefreshPower();
                if (couldMove != MovementAvailable) ConfigurationRevision++;
                Revision++;
            }
            if (effect is CloakEffect cloak)
            {
                StartCloak(plan.Definition.Id, tick, cloak.EnergyPerSec, cooldown, owner, equipment);
            }
            else
            {
                if (effect is ShieldBlockEffect block)
                    StartShieldBlock(tick, block, plan.Definition, equipment);
                if (cooldown > 0 && effect is not DeployOrbEffect) StartAbilityCooldown(plan.Definition.Id, deadline, owner);
            }
            return AbilityActivationResult.Accepted;
        }
        finally
        {
            if (!accepted && cost > 0) _energySystem.Install(energy, _energySystem.BatteryIdentity, depleted);
            _committing = context.Target._committing = false;
        }
    }

    internal bool IsInvulnerable => _conditions.Contains("invulnerable");

    internal AbilityActivationResult? BehaviourRejection(SupportedBehaviour behaviour)
    {
        if (Blocked(behaviour.Definition.BlockedByConditions)) return AbilityActivationResult.BlockedByCondition;
        foreach (var modifier in behaviour.Modifiers)
            if (modifier.Stat == StatSystem.ShipStat.ShieldCapacity && !InstalledShipConfiguration.HasShieldGenerator)
                return AbilityActivationResult.ShieldUnavailable;
        return null;
    }

    internal AbilityActivationResult? RestoreRejection(RestoreResourceEffect restore, long tick,
        out ResourceState resource, double reservedEnergy = 0)
    {
        resource = restore.StatId switch { "shield" => Shield, "energy_storage" => Energy, _ => Health };
        if (Blocked(restore.BlockedByConditions)) return AbilityActivationResult.BlockedByCondition;
        if (restore.StatId == "shield" && (!InstalledShipConfiguration.HasShieldGenerator || IsCloaked ||
            !ShieldsAvailable || tick < ShieldDowntimeDeadline || resource.Current >= resource.Capacity))
            return AbilityActivationResult.ShieldUnavailable;
        var current = restore.StatId == "energy_storage" ? resource.Current - reservedEnergy : resource.Current;
        return current >= resource.Capacity ? AbilityActivationResult.BlockedByCondition : null;
    }

    internal AbilityActivationResult ApplyAbilityEffect(AbilityRuntime runtime, EffectDefinition effect,
        long tick, long instance, string? casterId, int faction, TargetCategories affectedTargets,
        EffectSource sourceId, AbilityDefinition? ability)
    {
        ShipEffectState.Runtime = runtime;
        if (effect is ApplyBehaviourEffect apply &&
            runtime.GameplayCatalogues.AbilityDefinitions.TryGetBehaviour(apply.BehaviourId, out var behaviour))
        {
            if (BehaviourRejection(behaviour) is { } rejection) return rejection;
            return ApplyBehaviour(behaviour, tick, instance, out _, default, casterId, faction, affectedTargets, sourceId,
                ability, runtime.GameplayCatalogues.Effects.GetIndexById(effect.Id) + 1)
                ? AbilityActivationResult.Accepted : AbilityActivationResult.BehaviourLimit;
        }
        if (effect is RemoveBehavioursEffect remove)
        {
            var previous = ResolvedShipStats;
            var movement = MovementAvailable;
            if (ShipEffectState.Dispel(remove, tick) == 0)
                return remove.AllowEmpty ? AbilityActivationResult.Accepted : AbilityActivationResult.BlockedByCondition;
            ShipEffectState.SynchronizeConditions(_conditions);
            ApplyStatConsequences(previous, movement);
            Revision++;
            return AbilityActivationResult.Accepted;
        }
        if (effect is DealDamageEffect damage)
        {
            if (IsInvulnerable) return AbilityActivationResult.BlockedByCondition;
            var interaction = runtime.GameplayCatalogues.DamageSources.GetById(damage.DamageSourceId)
                .Interaction(ItemSystem.WeaponDeliveryType.HitScan);
            ResolveDamage(new CombatSystem.DamageRequest(damage.Amount, interaction.ShieldDamageMultiplier,
                interaction.HullDamageMultiplier, interaction.ArmorPenetrationPercent), tick, publish: false,
                attackerInstance: runtime.CasterInstance(casterId));
            return AbilityActivationResult.Accepted;
        }
        if (effect is RestoreResourceEffect restore)
        {
            if (RestoreRejection(restore, tick, out var resource) is { } rejection) return rejection;
            var amount = restore.Amount.Kind == ResourceAmountKind.Flat ? restore.Amount.Value :
                restore.Amount.Value * resource.Capacity;
            var current = Math.Min(resource.Capacity, resource.Current + amount);
            var revision = checked(Revision + 1);
            switch (restore.StatId)
            {
                case "shield": ChangeShield(current); break;
                case "energy_storage":
                    var movement = MovementAvailable;
                    _energySystem.Install(current, _energySystem.BatteryIdentity, false);
                    RefreshPower();
                    if (movement != MovementAvailable) ConfigurationRevision++;
                    break;
                case "health": _healthSystem.Install(current); break;
                default: return AbilityActivationResult.UnsupportedAbility;
            }
            Revision = revision;
            return AbilityActivationResult.Accepted;
        }
        if (effect is ReviveEffect revive)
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

    internal void SetCoverage(in BehaviourInstance instance, TemporaryArea? covering, long tick)
    {
        var revision = ShipEffectState.Revision;
        var previous = ResolvedShipStats;
        var movement = MovementAvailable;
        ShipEffectState.SetCoverage(instance.RuntimeId, covering, tick);
        if (revision == ShipEffectState.Revision) return;
        ShipEffectState.SynchronizeConditions(_conditions);
        ApplyStatConsequences(previous, movement);
        Revision++;
        PublishChanges();
    }

    internal bool Blocked(System.Collections.Generic.IReadOnlyList<string> blockers)
    {
        for (var i = 0; i < blockers.Count; i++) if (_conditions.Contains(blockers[i])) return true;
        return false;
    }
}
