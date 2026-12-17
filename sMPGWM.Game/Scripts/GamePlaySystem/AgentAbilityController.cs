using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed class AgentAbilityController
{
    private readonly ShipController _ship;
    private readonly IReadOnlyList<AbilitySourceEntry> _abilities;
    private readonly AgentAbilityPolicy[]? _policies;

    public AgentAbilityController(ShipController ship, IReadOnlyList<AgentAbilityPolicy>? policies = null)
    {
        ArgumentNullException.ThrowIfNull(ship);
        _ship = ship;
        _abilities = ship.Definition.Enemy?.Abilities ??
            throw new ArgumentException("Agent abilities require an enemy definition.", nameof(ship));
        if (policies == null) return;
        _policies = new AgentAbilityPolicy[policies.Count];
        for (var i = 0; i < policies.Count; i++) _policies[i] = policies[i];
    }

    public bool TrySupport(GameWorld world, AbilityRuntime runtime, long tick)
    {
        if (!world.AuthoritativeItems || _ship.Agent is not { } agent || _ship.ControllingPlayer != null ||
            !_ship.ShipRuntime.AbilityAdmissionAvailable || !_ship.ShipRuntime.IsAlive || !world.Entities.TryGetValue(_ship.EntityId, out var registered) ||
            !ReferenceEquals(registered, _ship)) return false;
        for (var index = 0; index < _abilities.Count; index++)
        {
            var id = _abilities[index].AbilityId;
            if (!TryGetTargets(id, out var targetSelf, out var targetCompanions) ||
                _ship.ShipRuntime.IsEnemyAbilityOnCooldown(id, tick) ||
                !runtime.GameplayCatalogues.AbilityDefinitions.TryGetPlan(id, out var plan) ||
                AbilityEligibility.CasterRejected(plan.Definition,
                    new AbilityActivationContext(_ship.ShipRuntime, _ship.ShipRuntime, 0), out _)) continue;
            if (targetSelf && (plan.Definition.Targets & TargetCategories.Self) != 0 &&
                (plan.Behaviour == null || !HasBehaviour(_ship.ShipRuntime, plan.Behaviour.Definition.Id)) &&
                Activate(world, runtime, id, _ship, 0, tick)) return true;
            if (!targetCompanions || agent.SquadId == 0) continue;
            ShipController? companion = null;
            var nearest = float.PositiveInfinity;
            foreach (var member in world.SquadMembershipIndex.GetMembers(agent.SquadId))
            {
                if (member.ControlledShip is not { } candidate || ReferenceEquals(candidate, _ship) ||
                    !ReferenceEquals(candidate.Agent, member) ||
                    !world.Entities.TryGetValue(candidate.EntityId, out var current) || !ReferenceEquals(current, candidate) ||
                    plan.Behaviour is { } behaviour && HasBehaviour(candidate.ShipRuntime, behaviour.Definition.Id)) continue;
                var distance = _ship.GlobalPosition.DistanceSquaredTo(candidate.GlobalPosition);
                var context = new AbilityActivationContext(_ship.ShipRuntime, candidate.ShipRuntime, distance);
                if (AbilityEligibility.Rejection(plan.Definition, plan.Targeting, context) != null ||
                    distance > nearest || distance == nearest && companion != null &&
                    string.CompareOrdinal(candidate.EntityId, companion.EntityId) >= 0) continue;
                nearest = distance;
                companion = candidate;
            }
            if (companion != null && Activate(world, runtime, id, companion, nearest, tick)) return true;
        }
        return false;
    }

    private bool Activate(GameWorld world, AbilityRuntime runtime, string id, ShipController recipient, float distanceSquared, long tick)
    {
        runtime.Bind(world);
        return runtime.Activate(id, new(_ship.ShipRuntime, recipient.ShipRuntime, distanceSquared)
            { Origin = _ship, Recipient = recipient }, tick) == AbilityActivationResult.Accepted;
    }

    private bool TryGetTargets(string abilityId, out bool targetSelf, out bool targetCompanions)
    {
        targetSelf = targetCompanions = _policies == null;
        if (_policies == null) return true;
        foreach (var policy in _policies)
        {
            if (policy.AbilityId != abilityId) continue;
            targetSelf = policy.TargetSelf;
            targetCompanions = policy.TargetCompanions;
            return true;
        }
        return false;
    }

    private static bool HasBehaviour(ShipRuntime runtime, string id)
    {
        var behaviours = runtime.ActiveBehaviours;
        for (var i = 0; i < behaviours.Count; i++)
            if (behaviours[i].DefinitionId == id) return true;
        return false;
    }
}
