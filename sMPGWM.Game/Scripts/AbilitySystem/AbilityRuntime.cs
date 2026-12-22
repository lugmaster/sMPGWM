using System;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed class AbilityRuntime : IDisposable
{
    private long _nextInstance;
    private bool _disposed;
    private GameWorld? _world;
    private int _depth;
    internal void Bind(GameWorld world) => _world = world;
    internal Guid CasterInstance(string? casterId) =>
        casterId != null && _world is { AuthoritativeItems: true } && _world.Entities.TryGetValue(casterId, out var caster)
            ? caster.ShipInstanceId : Guid.Empty;
    internal long NextIdentity() => checked(++_nextInstance);
    public GameplayCatalogues GameplayCatalogues { get; }
    internal event Action<ConsumableUse>? ConsumableUsed;
    internal event Action<ShipController, long>? PurgeAccepted;

    public AbilityRuntime(GameplayCatalogues definitions)
    {
        GameplayCatalogues = definitions;
    }
    public AbilityActivationResult ApplySourceBehaviour(ShipRuntime target, string behaviourId, BehaviourSource source, long tick)
    {
        if (_disposed) return AbilityActivationResult.SessionEnded;
        if (!source.IsValid || source.Kind == BehaviourSourceKind.None || tick < 0)
            return AbilityActivationResult.InvalidGameplayValues;
        if (source.Kind != BehaviourSourceKind.Area || !GameplayCatalogues.AbilityDefinitions.TryGetBehaviour(behaviourId, out var behaviour) ||
            behaviour.Definition.ContinuousDamage == null) return AbilityActivationResult.UnsupportedAbility;
        if (!target.IsAlive) return AbilityActivationResult.TargetIsNotALivingAlly;
        if (target.Blocked(behaviour.Definition.BlockedByConditions)) return AbilityActivationResult.BlockedByCondition;
        if (target.ShipEffectState.Contains(behaviourId, source)) return AbilityActivationResult.Accepted;
        var identity = NextIdentity();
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
        target.ResolveDamage(CombatSystem.DamageRequest.Neutral(damage.DamagePerSecond * intensity * step.DeltaSeconds), step.Tick);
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
    {
        if (_disposed) return AbilityActivationResult.SessionEnded;
        if (context.Caster.Enemy is not { } enemy || !enemy.TryGetAbility(abilityId, out var entry))
            return AbilityActivationResult.AbilityNotGranted;
        return ActivateEntry(entry, context, tick, 0, null, 0);
    }

    internal static EffectSource SourceFor(ItemDefinition? item) => item switch
    {
        null => EffectSource.None,
        PsionicRuntimeItemDefinition => EffectSource.Runtime,
        ConsumableItemDefinition => EffectSource.Consumable,
        WeaponItemDefinition => EffectSource.Weapon,
        _ => EffectSource.Equipment
    };

    internal AbilityActivationResult ActivateEntry(AbilitySourceEntry entry, in AbilityActivationContext context,
        long tick, long owner, ItemEntity? provider, int index, Action? commitSource = null)
    {
        var abilityId = entry.AbilityId;
        if (_disposed) return AbilityActivationResult.SessionEnded;
        if (!context.Caster.AbilityAdmissionAvailable || context.Caster.DockingControlsLocked) return AbilityActivationResult.AbilityNotGranted;
        if (!GameplayCatalogues.AbilityDefinitions.TryGetPlan(abilityId, out var plan))
            return GameplayCatalogues.AbilityDefinitions.TryGetById(abilityId, out _) ? AbilityActivationResult.UnsupportedAbility : AbilityActivationResult.AbilityNotGranted;
        var consumable = provider?.ItemDefinition as ConsumableItemDefinition;
        var equipment = consumable == null ? provider : null;
        var sourceId = SourceFor(provider?.ItemDefinition);
        if (AbilityEligibility.Rejection(plan.Definition, plan.Targeting, context, consumable) is { } rejection) return rejection;
        if (tick < 0) return AbilityActivationResult.InvalidGameplayValues;
        if (tick < context.Caster.Deadline(abilityId, owner) || equipment != null && tick < equipment.CooldownDeadlineTicks[index]) return AbilityActivationResult.OnCooldown;
        var orbAbility = -1;
        if (plan.Effect is DeployOrbEffect orb)
        {
            if (_world is not { AuthoritativeItems: true } || context.Origin == null || equipment == null ||
                owner <= 0 || owner != (long)equipment.Id.Value || tick < context.Caster.AuthoritativeTick)
                return AbilityActivationResult.InvalidGameplayValues;
            orbAbility = GameplayCatalogues.AbilityDefinitions.GetIndexById(abilityId);
            if (context.Detonate)
            {
                var result = _world.DetonateOrb(this, context.Origin.EntityId, owner, orbAbility, tick);
                if (result == AbilityActivationResult.Accepted) context.Caster.Decloak(tick);
                return result;
            }
            if (!_world.CanDeployOrb(owner, orbAbility)) return AbilityActivationResult.Busy;
            if (!context.Destination.IsFinite() ||
                tick > NetworkSystem.SnapshotEnvelope.MaxTick - SimulationTiming.MillisecondsToTicks(orb.DurationMs) - entry.CooldownTicks)
                return AbilityActivationResult.InvalidGameplayValues;
        }
        long instance;
        ConsumableUse? consumableUse = null;
        try
        {
            if (plan.Effect is CloakEffect or ShieldBlockEffect or TeleportEffect && tick < context.Caster.AuthoritativeTick)
                return AbilityActivationResult.InvalidGameplayValues;
            var cooldown = entry.CooldownTicks;
            var deadline = checked(tick + cooldown);
            if (!AbilityEligibility.CanPay(context.Caster, plan.Effect, entry.EnergyCost, out var cost))
                return AbilityActivationResult.InsufficientEnergy;
            if (plan.Effect is LaunchProjectileEffect && (_world == null || context.Origin == null ||
                context.Recipient == null || !_world.Projectiles.CanLaunch())) return AbilityActivationResult.Busy;
            if (plan.Effect is CreateAreaEffect && (_world == null || context.Origin == null ||
                !_world.CanCreateArea)) return AbilityActivationResult.Busy;
            if (plan.Effect is ShieldBlockEffect)
            {
                if (!context.Caster.ShieldProtectionAvailable) return AbilityActivationResult.ShieldUnavailable;
                if (context.Caster.Energy.Current <= 0) return AbilityActivationResult.InsufficientEnergy;
                if (context.Caster.IsBlocking) return AbilityActivationResult.Busy;
            }
            if (plan.Effect is TeleportEffect && context.TeleportShip == null)
                return AbilityActivationResult.DestinationBlocked;
            if (cooldown > 0)
            {
                _ = checked(context.Caster.Revision + 2);
                context.Caster.ValidateAbilityCooldown(abilityId, deadline, owner);
            }
            // Reserve identity before publishing state changes; observers may activate another ability.
            instance = NextIdentity();
            if (consumable != null && context.Origin is { } caster && context.Recipient is { } target)
                consumableUse = new(tick, instance, caster.EntityId, target.EntityId,
                    GameplayCatalogues.Items.GetIndexById(consumable.Id), caster.GlobalTransform * caster.ShipRuntime.ToolFixturePoint);
            var affectedTargets = consumable?.AffectedTargets ?? plan.Definition.AffectedTargets ?? TargetCategories.None;
            var result = context.Caster.CommitAbility(this, context, plan, tick, instance, cost, cooldown, deadline, owner,
                equipment, affectedTargets, sourceId);
            if (result != AbilityActivationResult.Accepted) return result;
            if (equipment != null && plan.Effect is not (CloakEffect or DeployOrbEffect))
                equipment.CooldownDeadlineTicks[index] = cooldown == 0 ? 0 : deadline;
            if (plan.Effect is LaunchProjectileEffect launch)
                _world!.Projectiles.LaunchAbility(_world, context.Origin!, context.Recipient!, launch, instance, tick,
                    GameplayCatalogues, consumable?.Targets ?? plan.Definition.Targets, affectedTargets, sourceId);
            else if (plan.Effect is CreateAreaEffect area)
                _world!.CreateArea(area, context.Destination, context.Origin!, instance, tick, GameplayCatalogues,
                    affectedTargets, sourceId, plan.Definition);
        }
        catch (Exception error) when (error is OverflowException or InvalidOperationException or ArgumentOutOfRangeException)
        { return AbilityActivationResult.InvalidGameplayValues; }
        // Observer failures must escape after commit, never masquerade as a rejected activation.
        if (orbAbility >= 0)
            _world!.DeployOrb(new(instance, orbAbility, owner, context.Origin!.EntityId, context.Caster.FactionId,
                context.Origin.GlobalPosition, context.Destination, tick) { SourceId = sourceId });
        if (plan.Effect is TeleportEffect && context.TeleportShip is { } ship)
        {
            ship.Teleport(context.Destination, ship.GlobalRotation, ship.Velocity);
            ship.ForceUpdateTransform();
        }
        commitSource?.Invoke();
        context.Target.PublishChanges();
        if (!ReferenceEquals(context.Target, context.Caster)) context.Caster.PublishChanges();
        if (consumableUse is { } use) ConsumableUsed?.Invoke(use);
        if (context.Recipient is { } recipient && plan.Effect is RemoveBehavioursEffect { Selector.FromPsionicRuntime: true })
            PurgeAccepted?.Invoke(recipient, tick);
        return AbilityActivationResult.Accepted;
    }

    internal void ActivateImpact(AbilitySourceEntry entry, ShipRuntime? caster, string shooterId, int factionId,
        ReadOnlySpan<ShipController> targets, long tick, EffectSource sourceId = EffectSource.Weapon)
    {
        if (_disposed || !GameplayCatalogues.AbilityDefinitions.TryGetPlan(entry.AbilityId, out var plan)) return;
        var cost = entry.EnergyCost;
        if (cost > 0 && (caster == null || !caster.PoweredSystemsAvailable || caster.DockingControlsLocked ||
            caster.Energy.Current < cost)) return;
        var charged = false;
        foreach (var target in targets)
        {
            var ship = target.ShipRuntime;
            if (!Eligible(ship, plan.Targeting) ||
                Execute(ship, plan.Effect, tick, NextIdentity(), shooterId, factionId,
                    plan.Definition.AffectedTargets ?? TargetCategories.None, sourceId, plan.Definition) != AbilityActivationResult.Accepted) continue;
            if (!charged && cost > 0)
            {
                caster!.TrySpendEnergy(cost);
                charged = true;
            }
            ship.PublishChanges();
        }
    }

    internal static bool Eligible(ShipRuntime target, TargetingDefinition profile) =>
        target.IsAlive && (!profile.MechanicalOnly || target.Mechanical);

    internal void Hook(ShipRuntime target, string effect, BehaviourInstance active, long tick)
    {
        if (!_disposed && target.IsAlive)
            Execute(target, GameplayCatalogues.Effects.GetById(effect), tick, NextIdentity(), active.CasterId,
                active.Faction, active.AffectedTargets, active.SourceId, active.Ability);
    }

    internal AbilityActivationResult Execute(ShipRuntime target, EffectDefinition effect, long tick, long instance,
        string? casterId, int faction, TargetCategories affectedTargets = TargetCategories.None,
        EffectSource sourceId = EffectSource.None, AbilityDefinition? ability = null)
    {
        if (_depth >= 32) return AbilityActivationResult.InvalidGameplayValues;
        _depth++;
        try
        {
            if (effect is SequenceEffect sequence)
            {
                var result = AbilityActivationResult.BlockedByCondition;
                for (var i = 0; i < sequence.EffectIds.Count; i++)
                {
                    var child = GameplayCatalogues.Effects.GetById(sequence.EffectIds[i]);
                    var outcome = Execute(target, child, tick, NextIdentity(), casterId, faction, affectedTargets, sourceId, ability);
                    if (outcome == AbilityActivationResult.Accepted) result = outcome;
                    else if (!sequence.ContinueOnFailure)
                        return result == AbilityActivationResult.Accepted ? result : outcome;
                }
                return result;
            }
            if (effect is SearchAreaEffect area && _world != null)
            {
                var profile = GameplayCatalogues.Targeting.GetById(area.TargetingId);
                var radius = profile.Radius!.Value;
                var child = GameplayCatalogues.Effects.GetById(area.EffectId);
                foreach (var carrier in _world.Ships)
                {
                    if (carrier.ShipRuntime != target) continue;
                    var centre = carrier.GlobalPosition;
                    foreach (var ship in _world.Ships)
                    {
                        if (ship != carrier && !affectedTargets.Allows(faction, ship.ShipRuntime.FactionId, ship.EntityId == casterId) ||
                            !Eligible(ship.ShipRuntime, profile) ||
                            ship.GlobalPosition.DistanceSquaredTo(centre) > radius * radius) continue;
                        if (Execute(ship.ShipRuntime, child, tick, NextIdentity(), casterId, faction, affectedTargets,
                            sourceId, ability) == AbilityActivationResult.Accepted)
                            ship.ShipRuntime.PublishChanges();
                    }
                    return AbilityActivationResult.Accepted;
                }
            }
            return target.ApplyAbilityEffect(this, effect, tick, instance, casterId, faction, affectedTargets, sourceId, ability);
        }
        finally { _depth--; }
    }

    public void Dispose()
    {
        _disposed = true;
        ConsumableUsed = null;
        PurgeAccepted = null;
    }
}
